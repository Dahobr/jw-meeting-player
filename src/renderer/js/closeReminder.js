/**
 * closeReminder.js
 * Decides whether to ask the user to create a playlist for the next meeting
 * when the application is closing. Pure logic, no DOM or IPC access.
 */
const CloseReminder = {
  /**
   * Extracts the creation time (ms) from an id like "playlist-1795254861928".
   * @param {string} id
   * @returns {number|null} The timestamp, or null if the id has another format.
   */
  parseIdTime(id) {
    const match = /^playlist-(\d+)$/.exec(String(id));
    return match ? parseInt(match[1], 10) : null;
  },

  /**
   * @param {string[]} playlistIds - Ids of the playlists that currently exist.
   * @param {string[]} playedIds - Ids of playlists played in this session. They may
   *   already be deleted; only the time embedded in the id is used.
   * @returns {boolean} True if the reminder dialog should be shown.
   */
  shouldRemind(playlistIds, playedIds) {
    const playedTimes = playedIds
      .map((id) => CloseReminder.parseIdTime(id))
      .filter((time) => time !== null);

    // Nothing usable was played: remind only when there is at most one playlist.
    if (playedTimes.length === 0) {
      return playlistIds.length <= 1;
    }

    // Something was played: a playlist newer than the newest played one is the
    // one prepared for the next meeting, so no reminder is needed.
    const newestPlayed = Math.max(...playedTimes);
    const hasNewer = playlistIds.some((id) => {
      const time = CloseReminder.parseIdTime(id);
      return time !== null && time > newestPlayed;
    });
    return !hasNewer;
  }
};

if (typeof module !== 'undefined') {
  module.exports = CloseReminder;
}
