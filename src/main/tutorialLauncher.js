/**
 * tutorialLauncher.js
 * Decides whether the tutorial opens at startup and in which mode. Pure logic.
 *
 * Modes:
 *  - "normal": the regular tutorial, from the beginning.
 *  - "yearly": opened once per calendar year directly on the "Texto do Ano" page,
 *    even if the user chose "Não abrir ao iniciar".
 */

/**
 * @param {Object} input
 * @param {boolean} input.tutorialSkipped - "Não abrir ao iniciar" is checked.
 * @param {number|null|undefined} input.noticeYear - Year for which the yearly page was last shown.
 * @param {number} input.currentYear - The current calendar year.
 * @returns {{open: boolean, mode?: 'normal'|'yearly', recordYear?: boolean}}
 */
function decideTutorialLaunch({ tutorialSkipped, noticeYear, currentYear }) {
  if (noticeYear !== currentYear) {
    // A user who never skipped the tutorial and has no recorded year (fresh install or
    // first run after this feature) already gets the full tutorial, which includes the
    // "Texto do Ano" section, so do not show the dedicated page on top of it.
    const getsFullTutorial = (noticeYear === null || noticeYear === undefined) && !tutorialSkipped;
    return { open: true, mode: getsFullTutorial ? 'normal' : 'yearly', recordYear: true };
  }

  if (tutorialSkipped) {
    return { open: false };
  }
  return { open: true, mode: 'normal', recordYear: false };
}

module.exports = { decideTutorialLaunch };
