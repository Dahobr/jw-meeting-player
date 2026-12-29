// tests/renderer/closeReminder.test.js

const CloseReminder = require('../../src/renderer/js/closeReminder.js');

describe('CloseReminder.parseIdTime', () => {
  test('extracts the timestamp from a playlist id', () => {
    expect(CloseReminder.parseIdTime('playlist-1795254861928')).toBe(1795254861928);
  });

  test('returns null for other formats', () => {
    expect(CloseReminder.parseIdTime('abc')).toBeNull();
    expect(CloseReminder.parseIdTime('playlist-12ab')).toBeNull();
    expect(CloseReminder.parseIdTime(undefined)).toBeNull();
  });
});

describe('CloseReminder.shouldRemind', () => {
  const A = 'playlist-1000';
  const B = 'playlist-2000';
  const C = 'playlist-3000';

  describe('when something was played', () => {
    test('reminds when the played playlist is the newest', () => {
      expect(CloseReminder.shouldRemind([A, B], [B])).toBe(true);
    });

    test('does not remind when a newer playlist exists (already prepared)', () => {
      expect(CloseReminder.shouldRemind([A, B, C], [B])).toBe(false);
    });

    test('reminds when only older playlists remain besides the played one', () => {
      expect(CloseReminder.shouldRemind([A, B], [B])).toBe(true);
    });

    test('still works when the played playlist was deleted (older ones remain)', () => {
      expect(CloseReminder.shouldRemind([A], [B])).toBe(true);
    });

    test('does not remind when the played playlist was deleted but a newer one exists', () => {
      expect(CloseReminder.shouldRemind([A, C], [B])).toBe(false);
    });

    test('reminds when every playlist was deleted', () => {
      expect(CloseReminder.shouldRemind([], [B])).toBe(true);
    });

    test('uses the newest of several played playlists', () => {
      expect(CloseReminder.shouldRemind([A, B, C], [A, B])).toBe(false);
      expect(CloseReminder.shouldRemind([A, B, C], [A, C])).toBe(true);
    });

    test('ignores playlists whose id has no timestamp', () => {
      expect(CloseReminder.shouldRemind([A, B, 'imported'], [B])).toBe(true);
    });
  });

  describe('when nothing was played', () => {
    test('reminds with a single playlist', () => {
      expect(CloseReminder.shouldRemind([A], [])).toBe(true);
    });

    test('reminds with no playlist', () => {
      expect(CloseReminder.shouldRemind([], [])).toBe(true);
    });

    test('does not remind with two or more playlists', () => {
      expect(CloseReminder.shouldRemind([A, B], [])).toBe(false);
    });

    test('falls back to the count rule when played ids have no timestamp', () => {
      expect(CloseReminder.shouldRemind([A, B], ['imported'])).toBe(false);
    });
  });
});
