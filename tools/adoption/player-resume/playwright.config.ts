import { defineConfig, devices } from '@playwright/test';

/**
 * Real-player resume journeys for adoption and backup recovery (#144).
 *
 * No `webServer`: tools/adoption/rehearse_player_resume.py starts the target
 * image for the import, and docker/state-roundtrip.sh owns the recovery containers.
 * Both exercise the production Web bundle supplied by the candidate image.
 */
const recovery = Boolean(process.env.RECOVERY_PLAYER_PHASE);
const baseURL = recovery ? process.env.RECOVERY_PLAYER_BASE_URL : process.env.ADOPTION_BASE_URL;
const outputDir = recovery ? process.env.RECOVERY_PLAYER_OUTPUT : process.env.ADOPTION_ARTIFACTS || '.';
if (!baseURL || !outputDir) {
    throw new Error('Set the base URL and output directory for the player rehearsal');
}

export default defineConfig({
    testDir: './tests',
    testMatch: recovery ? 'recovery.spec.ts' : 'resume.spec.ts',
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
        screenshot: recovery ? 'off' : 'only-on-failure',
        trace: recovery ? 'off' : 'retain-on-failure',
        video: 'off'
    },
    projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'], locale: 'fr-FR' } }],
    outputDir: outputDir + '/test-results'
});
