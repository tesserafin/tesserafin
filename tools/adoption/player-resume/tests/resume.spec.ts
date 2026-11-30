import { expect, test, type Request } from '@playwright/test';
import { mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { openFromContinueWatching, resumeControl, samplePlayer, signIn, waitForPlayback, type Account } from './player';

/**
 * After a Jellyfin import, each account signs in to the production Web client,
 * opens "Continue Watching", presses "Resume" and the test measures where the
 * player actually starts.
 *
 * The position is read from three independent places:
 *  - the <video> element's currentTime once it is really playing, adjusted by
 *    the transcoding offset when the server streams from a later start point;
 *  - the PositionTicks the client reports to /Sessions/Playing;
 *  - the burnt-in media timestamp, kept as a screenshot for a human reader.
 * The first one is the measurement the rehearsal grades.
 *
 * tools/adoption/rehearse_player_resume.py owns the containers and the import;
 * it hands over the accounts and reads ADOPTION_RESULTS back.
 */

const accounts: (Account & { expectedSeconds: number })[] = JSON.parse(process.env.ADOPTION_ACCOUNTS || '[]');
const itemId = process.env.ADOPTION_ITEM_ID || '';
const itemName = process.env.ADOPTION_ITEM_NAME || '';
const artifacts = process.env.ADOPTION_ARTIFACTS || 'player-artifacts';
const results: Record<string, unknown>[] = [];

const TICKS = 10_000_000;

test.describe.configure({ mode: 'serial' });

test.beforeAll(() => {
    expect(accounts.length, 'ADOPTION_ACCOUNTS').toBeGreaterThan(0);
    expect(itemId, 'ADOPTION_ITEM_ID').not.toBe('');
    mkdirSync(artifacts, { recursive: true });
});

test.afterAll(() => {
    const out = process.env.ADOPTION_RESULTS;
    if (out && results.length === accounts.length) writeFileSync(out, JSON.stringify(results));
});

for (const account of accounts) {
    test(`${account.role} resumes the imported position`, async ({ page }) => {
        const playing: { path: string; body: Record<string, unknown> }[] = [];
        page.on('request', (request: Request) => {
            const path = new URL(request.url()).pathname;
            if (request.method() === 'POST' && /\/Sessions\/Playing(\/Progress)?$/.test(path)) {
                try {
                    playing.push({ path, body: request.postDataJSON() });
                } catch { /* not JSON */ }
            }
        });

        await signIn(page, account);
        await openFromContinueWatching(page, itemId);

        // Details page → "Resume". Its title carries the position it will use.
        const resume = resumeControl(page);
        await expect(resume, 'Resume button').toBeVisible();
        const resumeLabel = (await resume.getAttribute('title')) || (await resume.textContent()) || '';
        await page.screenshot({ path: join(artifacts, `${account.role}-details.png`) });
        await resume.click();

        // Wait for real playback, not just a mounted element.
        await waitForPlayback(page);
        const first = await samplePlayer(page);
        await page.screenshot({ path: join(artifacts, `${account.role}-playing.png`) });
        await page.waitForTimeout(4_000);
        const later = await samplePlayer(page);

        // A transcoded stream starts at the requested offset and its media
        // timeline restarts at 0; the offset is in the stream URL.
        const url = new URL(first.src, page.url());
        const offsetTicks = Number(url.searchParams.get('StartTimeTicks') || url.searchParams.get('startTimeTicks') || 0);
        const offset = offsetTicks / TICKS;
        const start = playing.find(p => p.path.endsWith('/Sessions/Playing'));
        const playMethod = (start?.body.PlayMethod as string) || 'unknown';
        expect(start?.body.ItemId, 'reported item').toBe(itemId);

        results.push({
            role: account.role,
            userId: account.userId,
            itemId,
            itemName,
            expectedSeconds: account.expectedSeconds,
            startSeconds: Math.round((first.currentTime + offset) * 100) / 100,
            laterSeconds: Math.round((later.currentTime + offset) * 100) / 100,
            reportedStartSeconds: Number(start?.body.PositionTicks ?? -1) / TICKS,
            transcodeOffsetSeconds: offset,
            playMethod,
            resumeLabel: resumeLabel.trim()
        });
    });
}
