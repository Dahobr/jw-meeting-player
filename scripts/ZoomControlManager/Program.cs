using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Collections.Generic;

namespace ZoomControlManager
{
    class Program
    {
        [DllImport("user32.dll")]
        static extern void mouse_event(int dwFlags, int dx, int dy, int dwData, int dwExtraInfo);
        private const int MOUSEEVENTF_LEFTDOWN = 0x02;
        private const int MOUSEEVENTF_LEFTUP = 0x04;

        [DllImport("user32.dll")]
        static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        static extern bool GetCursorPos(out Point lpPoint);

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetWindowsHookEx(int idHook, MouseHookDelegate lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll")]
        static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern uint GetDoubleClickTime();

        [DllImport("user32.dll")]
        static extern IntPtr GetDC(IntPtr hwnd);

        [DllImport("user32.dll")]
        static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

        [DllImport("gdi32.dll")]
        static extern uint GetPixel(IntPtr hdc, int nXPos, int nYPos);

        private delegate IntPtr MouseHookDelegate(int nCode, IntPtr wParam, IntPtr lParam);
        private const int WH_MOUSE_LL = 14;
        private const int WM_LBUTTONDOWN = 0x0201;

        // Max time to wait for the user's double-click while capturing coordinates.
        private const int CAPTURE_TIMEOUT_MS = 180000;

        private static IntPtr hookId = IntPtr.Zero;
        private static DateTime lastClickTime = DateTime.MinValue;

        // The hook delegate MUST be kept in a static field. A delegate passed only to
        // SetWindowsHookEx is otherwise garbage collected while the message loop idles,
        // and the next mouse click crashes the process (0xc000041d / NullReferenceException).
        private static MouseHookDelegate hookProc;

        // Values captured inside the hook callback; the callback itself stays minimal.
        private static volatile bool captured = false;
        private static int capturedX = -1, capturedY = -1;
        private static Color capturedColor = Color.Empty;

        private static string logPath;

        static void Main(string[] args)
        {
            InitLog();
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                Log("UNHANDLED EXCEPTION: " + e.ExceptionObject);
            };

            try
            {
                Run(args);
            }
            catch (Exception ex)
            {
                Log("FATAL: " + ex);
            }
        }

        static void Run(string[] args)
        {
            string mode = "semi";
            int x = -1, y = -1;

            foreach (var arg in args)
            {
                if (arg.StartsWith("--mode=")) mode = arg.Substring(7);
                else if (arg.StartsWith("--x=")) int.TryParse(arg.Substring(4), out x);
                else if (arg.StartsWith("--y=")) int.TryParse(arg.Substring(4), out y);
            }

            Log(string.Format("START pid={0} args=[{1}] mode={2} x={3} y={4}",
                System.Diagnostics.Process.GetCurrentProcess().Id, string.Join(" ", args), mode, x, y));

            if (mode == "stop")
            {
                // Only toggle Zoom's share state (Alt+S) and exit. No hook, no waiting.
                SendAltS();
                Log("STOP: Alt+S sent");
            }
            else if (mode == "auto" || mode == "semi")
            {
                if (x != -1 && y != -1)
                {
                    MonitorShareFlow(x, y, mode);
                }
                else
                {
                    CaptureAndMonitor();
                }
            }

            Log("EXIT");
        }

        static void CaptureAndMonitor()
        {
            Console.WriteLine("[C#] Triggering Alt+S and waiting for double-click capture...");
            Console.Out.Flush();
            SendAltS();

            uint dbClickTime = GetDoubleClickTime();

            hookProc = (nCode, wParam, lParam) =>
            {
                try
                {
                    if (nCode >= 0 && wParam == (IntPtr)WM_LBUTTONDOWN && !captured)
                    {
                        DateTime now = DateTime.Now;
                        if ((now - lastClickTime).TotalMilliseconds <= dbClickTime)
                        {
                            // Double-click detected. Only record values here; report after the loop.
                            Point p;
                            GetCursorPos(out p);
                            capturedX = p.X;
                            capturedY = p.Y;
                            capturedColor = GetColorAt(p.X, p.Y);
                            captured = true;
                            Application.Exit();
                        }
                        lastClickTime = now;
                    }
                }
                catch (Exception ex)
                {
                    // Never let an exception escape into the OS callback.
                    try { Log("HOOK CALLBACK ERROR: " + ex); } catch { }
                }
                return CallNextHookEx(hookId, nCode, wParam, lParam);
            };

            hookId = SetWindowsHookEx(WH_MOUSE_LL, hookProc, IntPtr.Zero, 0);
            if (hookId == IntPtr.Zero)
            {
                Log("SetWindowsHookEx FAILED, lastError=" + Marshal.GetLastWin32Error());
                return;
            }
            Log("Hook installed, waiting for double-click");

            // Safety net: never wait forever and leave a global mouse hook behind.
            var timeoutTimer = new System.Windows.Forms.Timer();
            timeoutTimer.Interval = CAPTURE_TIMEOUT_MS;
            timeoutTimer.Tick += (s, e) =>
            {
                Log("Capture TIMEOUT, no double-click received");
                Application.Exit();
            };
            timeoutTimer.Start();

            Application.Run();
            timeoutTimer.Stop();
            UnhookWindowsHookEx(hookId);
            hookId = IntPtr.Zero;

            if (!captured)
            {
                return;
            }

            Log(string.Format("Captured coords {0},{1} color={2}", capturedX, capturedY, capturedColor));
            Console.WriteLine(string.Format("[C#] COORDS:{0},{1}", capturedX, capturedY));
            // Also send STARTED here so JS resumes playback immediately
            Console.WriteLine("[C#] STARTED");
            Console.Out.Flush();

            Console.WriteLine("[C#] Monitoring for completion (window close)...");
            Console.Out.Flush();

            // Monitor for window closure
            for (int i = 0; i < 200; i++)
            {
                Thread.Sleep(500);
                if (!ColorsAreClose(GetColorAt(capturedX, capturedY), capturedColor, 20))
                {
                    Console.WriteLine("[C#] COMPLETED");
                    Console.Out.Flush();
                    Log("COMPLETED (capture mode)");
                    break;
                }
            }
        }

        static void MonitorShareFlow(int x, int y, string mode)
        {
            Color initialColor = GetColorAt(x, y);
            Log(string.Format("Share flow: initialColor={0} at {1},{2}", initialColor, x, y));
            SendAltS();

            bool opened = false;
            for (int i = 0; i < 50; i++)
            {
                Thread.Sleep(200);
                if (!ColorsAreClose(GetColorAt(x, y), initialColor, 20))
                {
                    opened = true;
                    Log(string.Format("Dialog detected after ~{0}ms, color={1}", (i + 1) * 200, GetColorAt(x, y)));
                    break;
                }
            }

            if (!opened)
            {
                Log("Dialog NOT detected within 10s (no click performed). Current color=" + GetColorAt(x, y));
                return;
            }

            Thread.Sleep(200);

            // AUTOMATIC CLICKING ONLY IN AUTO MODE
            if (mode == "auto")
            {
                Point originalPos;
                GetCursorPos(out originalPos);

                SetCursorPos(x, y);
                Thread.Sleep(100);

                mouse_event(MOUSEEVENTF_LEFTDOWN, x, y, 0, 0);
                mouse_event(MOUSEEVENTF_LEFTUP, x, y, 0, 0);
                Thread.Sleep(100);
                mouse_event(MOUSEEVENTF_LEFTDOWN, x, y, 0, 0);
                mouse_event(MOUSEEVENTF_LEFTUP, x, y, 0, 0);

                Thread.Sleep(100);
                SetCursorPos(originalPos.X, originalPos.Y);

                Log("Auto double-click performed");
                Console.WriteLine("[C#] STARTED");
                Console.Out.Flush();
            }

            for (int i = 0; i < 200; i++)
            {
                Thread.Sleep(200);
                if (ColorsAreClose(GetColorAt(x, y), initialColor, 20))
                {
                    if (mode == "semi")
                    {
                        Console.WriteLine("[C#] STARTED");
                    }
                    Console.WriteLine("[C#] COMPLETED");
                    Console.Out.Flush();
                    Log("COMPLETED (share flow)");
                    return;
                }
            }
            Log("Dialog did not close within 40s");
        }

        public static Color GetColorAt(int x, int y)
        {
            IntPtr hdc = GetDC(IntPtr.Zero);
            uint pixel = GetPixel(hdc, x, y);
            ReleaseDC(IntPtr.Zero, hdc);

            byte r = (byte)(pixel & 0x000000FF);
            byte g = (byte)((pixel & 0x0000FF00) >> 8);
            byte b = (byte)((pixel & 0x00FF0000) >> 16);
            return Color.FromArgb(r, g, b);
        }

        static void SendAltS()
        {
            SendKeys.SendWait("%s");
        }

        static bool ColorsAreClose(Color c1, Color c2, int tolerance)
        {
            return Math.Abs(c1.R - c2.R) <= tolerance &&
                   Math.Abs(c1.G - c2.G) <= tolerance &&
                   Math.Abs(c1.B - c2.B) <= tolerance;
        }

        // ---- Diagnostic log: %APPDATA%\jw-meeting-player\logs\zoom-manager.log ----

        static void InitLog()
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "jw-meeting-player", "logs");
                Directory.CreateDirectory(dir);
                logPath = Path.Combine(dir, "zoom-manager.log");

                // Simple rotation to keep the file small.
                var fi = new FileInfo(logPath);
                if (fi.Exists && fi.Length > 512 * 1024)
                {
                    string old = logPath + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(logPath, old);
                }
            }
            catch
            {
                logPath = null;
            }
        }

        static void Log(string message)
        {
            if (logPath == null) return;
            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + Environment.NewLine;
                lock (typeof(Program))
                {
                    File.AppendAllText(logPath, line);
                }
            }
            catch
            {
                // Logging must never break the tool.
            }
        }
    }
}
