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

        [DllImport("gdi32.dll")]
        static extern int GetDeviceCaps(IntPtr hdc, int nIndex);

        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int count);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        private delegate IntPtr MouseHookDelegate(int nCode, IntPtr wParam, IntPtr lParam);
        private const int WH_MOUSE_LL = 14;
        private const int WM_LBUTTONDOWN = 0x0201;

        // Max time to wait for the user's double-click while capturing coordinates.
        private const int CAPTURE_TIMEOUT_MS = 180000;

        // Per-channel tolerance when comparing two colors. Zoom's dark dialog (36,36,36) differs
        // from a dark app background (22,31,40) by only 14, so this must stay small.
        private const int COLOR_TOLERANCE = 8;
        // Number of the 9 sampled points that must change to count as "dialog opened/closed".
        private const int GRID_MIN_CHANGED = 5;
        private const int GRID_STEP = 20;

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
                if (!ColorsAreClose(GetColorAt(capturedX, capturedY), capturedColor, COLOR_TOLERANCE))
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
            Color[] initialGrid = GetGridColors(x, y);
            Log(string.Format("Share flow: initialColor={0} at {1},{2}", initialGrid[4], x, y));
            LogEnvironment();
            Log("Before Alt+S: " + DescribeForeground(x, y) + " " + DescribeArea(x, y));
            SendAltS();

            // Two independent signals that the share dialog opened:
            //  "window": the foreground window belongs to Zoom and contains the target point
            //  "color" : at least GRID_MIN_CHANGED of 9 sampled points changed noticeably
            string openedBy = null;
            Color[] openGrid = null;
            int pollMs = 100;
            int maxPolls = 100; // 10 seconds
            for (int i = 0; i < maxPolls; i++)
            {
                Thread.Sleep(pollMs);
                string fgInfo;
                if (IsZoomWindowAt(x, y, out fgInfo))
                {
                    openedBy = "window";
                    openGrid = GetGridColors(x, y);
                    Log(string.Format("Dialog detected by WINDOW after ~{0}ms: {1}", (i + 1) * pollMs, fgInfo));
                    break;
                }
                Color[] grid = GetGridColors(x, y);
                int changed = CountChanged(grid, initialGrid);
                if (changed >= GRID_MIN_CHANGED)
                {
                    openedBy = "color";
                    openGrid = grid;
                    Log(string.Format("Dialog detected by COLOR after ~{0}ms: {1}/9 points changed, {2}",
                        (i + 1) * pollMs, changed, fgInfo));
                    break;
                }
                // Once per second, record what we see.
                if (i % 10 == 9)
                {
                    Log(string.Format("Poll {0}ms: {1} changed={2}/9 {3}", (i + 1) * pollMs, fgInfo, changed, DescribeArea(x, y)));
                }
            }

            if (openedBy == null)
            {
                Log("Dialog NOT detected within 10s (no click performed). " + DescribeForeground(x, y) + " " + DescribeArea(x, y));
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

            // The dialog is closed once the signal that detected it is gone. For the color
            // signal the reference is the dialog's own color, not the (similar) background.
            for (int i = 0; i < 200; i++)
            {
                Thread.Sleep(200);
                bool stillOpen;
                if (openedBy == "window")
                {
                    string ignored;
                    stillOpen = IsZoomWindowAt(x, y, out ignored);
                }
                else
                {
                    stillOpen = CountChanged(GetGridColors(x, y), openGrid) < GRID_MIN_CHANGED;
                }
                if (!stillOpen)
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

        // ---- Detection helpers ----

        // Colors of a 3x3 grid (GRID_STEP px apart) centered on the point; index 4 is the center.
        static Color[] GetGridColors(int x, int y)
        {
            var result = new Color[9];
            IntPtr hdc = GetDC(IntPtr.Zero);
            try
            {
                int k = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        uint pixel = GetPixel(hdc, x + dx * GRID_STEP, y + dy * GRID_STEP);
                        result[k++] = Color.FromArgb((byte)(pixel & 0xFF), (byte)((pixel >> 8) & 0xFF), (byte)((pixel >> 16) & 0xFF));
                    }
                }
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, hdc);
            }
            return result;
        }

        static int CountChanged(Color[] current, Color[] reference)
        {
            int changed = 0;
            for (int i = 0; i < current.Length; i++)
            {
                if (!ColorsAreClose(current[i], reference[i], COLOR_TOLERANCE)) changed++;
            }
            return changed;
        }

        // True when the foreground window belongs to a Zoom process and contains (x, y).
        // The process name is used instead of the (localized) window title.
        static bool IsZoomWindowAt(int x, int y, out string info)
        {
            info = "";
            try
            {
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero)
                {
                    info = "fg=none";
                    return false;
                }
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                string proc = "?";
                try { proc = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { }

                RECT r;
                bool hasRect = GetWindowRect(h, out r);
                bool inside = hasRect && x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
                var sb = new System.Text.StringBuilder(256);
                GetWindowText(h, sb, sb.Capacity);
                info = string.Format("fg proc={0} title=\"{1}\" rect=[{2},{3},{4},{5}] inside={6}",
                    proc, sb, r.Left, r.Top, r.Right, r.Bottom, inside);
                return inside && proc.StartsWith("Zoom", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                info = "fg error: " + ex.Message;
                return false;
            }
        }

        static string DescribeForeground(int x, int y)
        {
            string info;
            IsZoomWindowAt(x, y, out info);
            return info;
        }

        // ---- Diagnostics helpers ----

        static string GetForegroundTitle()
        {
            try
            {
                var sb = new System.Text.StringBuilder(256);
                GetWindowText(GetForegroundWindow(), sb, sb.Capacity);
                return sb.ToString();
            }
            catch (Exception ex)
            {
                return "(error: " + ex.Message + ")";
            }
        }

        // Colors at the point and at four points 12px away, as "R,G,B" values.
        static string DescribeArea(int x, int y)
        {
            int[,] offsets = { { 0, 0 }, { -12, 0 }, { 12, 0 }, { 0, -12 }, { 0, 12 } };
            var parts = new List<string>();
            for (int i = 0; i < offsets.GetLength(0); i++)
            {
                Color c = GetColorAt(x + offsets[i, 0], y + offsets[i, 1]);
                parts.Add(string.Format("({0},{1})={2},{3},{4}", offsets[i, 0], offsets[i, 1], c.R, c.G, c.B));
            }
            return "area[" + string.Join(" ", parts.ToArray()) + "]";
        }

        // Logs display scaling. If the desktop size differs from the DC size, this
        // process is DPI-virtualized and pixel coordinates may not match the screen.
        static void LogEnvironment()
        {
            try
            {
                IntPtr hdc = GetDC(IntPtr.Zero);
                int horzRes = GetDeviceCaps(hdc, 8);          // HORZRES
                int vertRes = GetDeviceCaps(hdc, 10);         // VERTRES
                int desktopH = GetDeviceCaps(hdc, 118);       // DESKTOPHORZRES
                int desktopV = GetDeviceCaps(hdc, 117);       // DESKTOPVERTRES
                int dpi = GetDeviceCaps(hdc, 88);             // LOGPIXELSX
                ReleaseDC(IntPtr.Zero, hdc);

                var screens = new List<string>();
                foreach (Screen s in Screen.AllScreens)
                {
                    screens.Add(string.Format("{0}x{1}@{2},{3}{4}", s.Bounds.Width, s.Bounds.Height,
                        s.Bounds.X, s.Bounds.Y, s.Primary ? "(primary)" : ""));
                }
                Log(string.Format("Env: DC={0}x{1} desktop={2}x{3} dpi={4} screens=[{5}]",
                    horzRes, vertRes, desktopH, desktopV, dpi, string.Join(" ", screens.ToArray())));
            }
            catch (Exception ex)
            {
                Log("LogEnvironment error: " + ex.Message);
            }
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
