import { defineConfig, devices } from '@playwright/test';

/**
 * The real-player resume journey of the backup-recovery rehearsal.
 *
 * No `webServer`: docker/state-roundtrip.sh owns the recovery containers and
 * exercises the production Web bundle supplied by the candidate image.
 */
const baseURL = process.env.RECOVERY_PLAYER_BASE_URL;
const outputDir = process.env.RECOVERY_PLAYER_OUTPUT;
if (!process.env.RECOVERY_PLAYER_PHASE || !baseURL || !outputDir) {
    throw new Error('Set the base URL and output directory for the player rehearsal');
}

export default defineConfig({
    testDir: './tests',
    testMatch: 'recovery.spec.ts',
    fullyParallel: false,
    workers: 1,
    forbidOnly: true,
    retries: 0,
    reporter: [['list']],
    timeout: 180_000,
    expect: { timeout: 30_000 },
    use: {
        baseURL,
        headless: true,
        // The fixture UI language matches the operator guide's wording.
        locale: 'fr-FR',
        actionTimeout: 30_000,
        navigationTimeout: 60_000,
        screenshot: 'off',
        trace: 'off',
        video: 'off'
    },
    projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'], locale: 'fr-FR' } }],
    outputDir: outputDir + '/test-results'
});
