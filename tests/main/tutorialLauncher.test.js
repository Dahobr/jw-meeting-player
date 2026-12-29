// tests/main/tutorialLauncher.test.js
const { decideTutorialLaunch } = require('../../src/main/tutorialLauncher');

describe('decideTutorialLaunch', () => {
    test('opens the yearly page when the year changed and the tutorial was skipped', () => {
        expect(decideTutorialLaunch({ tutorialSkipped: true, noticeYear: 2026, currentYear: 2027 }))
            .toEqual({ open: true, mode: 'yearly', recordYear: true });
    });

    test('opens the yearly page when the year changed even if the tutorial is not skipped', () => {
        expect(decideTutorialLaunch({ tutorialSkipped: false, noticeYear: 2026, currentYear: 2027 }))
            .toEqual({ open: true, mode: 'yearly', recordYear: true });
    });

    test('does not open anything later in the same year when skipped', () => {
        expect(decideTutorialLaunch({ tutorialSkipped: true, noticeYear: 2027, currentYear: 2027 }))
            .toEqual({ open: false });
    });

    test('opens the normal tutorial later in the same year when not skipped', () => {
        expect(decideTutorialLaunch({ tutorialSkipped: false, noticeYear: 2027, currentYear: 2027 }))
            .toEqual({ open: true, mode: 'normal', recordYear: false });
    });

    test('gives the full tutorial and records the year when there is no recorded year and not skipped', () => {
        expect(decideTutorialLaunch({ tutorialSkipped: false, noticeYear: null, currentYear: 2026 }))
            .toEqual({ open: true, mode: 'normal', recordYear: true });
        expect(decideTutorialLaunch({ tutorialSkipped: false, noticeYear: undefined, currentYear: 2026 }))
            .toEqual({ open: true, mode: 'normal', recordYear: true });
    });

    test('shows the yearly page once to existing users who skipped the tutorial (upgrade)', () => {
        expect(decideTutorialLaunch({ tutorialSkipped: true, noticeYear: null, currentYear: 2026 }))
            .toEqual({ open: true, mode: 'yearly', recordYear: true });
    });
});
