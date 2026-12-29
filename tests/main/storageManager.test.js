// tests/main/storageManager.test.js
const storageManager = require('../../src/main/storageManager');
const path = require('path');
const fs = require('fs');

jest.mock('electron', () => ({
    app: {
        getPath: jest.fn().mockReturnValue('mock-user-data'),
        getAppPath: jest.fn().mockReturnValue('mock-app-path')
    },
    ipcMain: {
        on: jest.fn(),
        handle: jest.fn(),
        removeHandler: jest.fn(),
        removeAllListeners: jest.fn()
    },
    shell: { openPath: jest.fn() },
    dialog: { showOpenDialog: jest.fn() }
}));

describe('StorageManager', () => {
    test('getPlaylistDownloadsDir should return path with playlistId and ensure it exists', () => {
        const playlistId = 'playlist-123';
        const expectedPath = path.join(storageManager.downloadsDir, playlistId);
        
        // Mock fs.existsSync and fs.mkdirSync
        const existsSyncSpy = jest.spyOn(fs, 'existsSync').mockReturnValue(false);
        const mkdirSyncSpy = jest.spyOn(fs, 'mkdirSync').mockImplementation(() => {});

        const result = storageManager.getPlaylistDownloadsDir(playlistId);
        
        expect(result).toBe(expectedPath);
        expect(mkdirSyncSpy).toHaveBeenCalledWith(expectedPath, { recursive: true });
        
        existsSyncSpy.mockRestore();
        mkdirSyncSpy.mockRestore();
    });
});

describe('StorageManager year verse image selection', () => {
    const os = require('os');
    let dir;

    // Creates a file whose modified time is set explicitly (seconds since epoch).
    const makeFile = (name, mtimeSec) => {
        const file = path.join(dir, name);
        fs.writeFileSync(file, 'x');
        fs.utimesSync(file, mtimeSec, mtimeSec);
        return file;
    };

    // Far in the future so that the file's own creation time never wins.
    const future = (days) => Math.floor(Date.now() / 1000) + days * 86400;

    beforeEach(() => {
        dir = fs.mkdtempSync(path.join(os.tmpdir(), 'jwmp-yearverse-'));
    });

    afterEach(() => {
        fs.rmSync(dir, { recursive: true, force: true });
    });

    test('returns null for a missing directory', () => {
        expect(storageManager._findImageInDir(path.join(dir, 'missing'))).toBeNull();
    });

    test('returns null when there is no image', () => {
        makeFile('notes.txt', future(1));
        expect(storageManager._findImageInDir(dir)).toBeNull();
    });

    test('returns the newest image regardless of file name order', () => {
        makeFile('texto do ano 2026.png', future(1));
        const newest = makeFile('Texto do ano (2027).png', future(2));
        expect(storageManager._findImageInDir(dir)).toBe(newest);
    });

    test('ignores files that are not images even if newer', () => {
        const image = makeFile('texto.png', future(1));
        makeFile('newer.txt', future(5));
        expect(storageManager._findImageInDir(dir)).toBe(image);
    });

    test('breaks ties by file name', () => {
        makeFile('a.png', future(3));
        const b = makeFile('b.png', future(3));
        expect(storageManager._findImageInDir(dir)).toBe(b);
    });
});
