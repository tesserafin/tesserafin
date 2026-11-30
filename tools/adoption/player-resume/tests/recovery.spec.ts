import { expect, test, type Page } from '@playwright/test';
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { openFromContinueWatching, resumeControl, samplePlayer, signIn, waitForIdle, waitForPlayback, type Account } from './player';

const phase = process.env.RECOVERY_PLAYER_PHASE;
const output = process.env.RECOVERY_PLAYER_OUTPUT!;
const positionFile = join(output, 'player-positions.json');
const seekSeconds = { admin: 70, member: 170 };
const accounts: (Account & { role: keyof typeof seekSeconds })[] = JSON.parse(process.env.RECOVERY_PLAYER_ACCOUNTS || '[]');
const ticksPerSecond = 10_000_000;
const baseline: { itemId: string; ticks: Record<string, number> } = phase === 'recover'
    ? JSON.parse(readFileSync(positionFile, 'utf8'))
    : { itemId: process.env.RECOVERY_PLAYER_ITEM_ID || '', ticks: {} };

test.describe.configure({ mode: 'serial' });

test.beforeAll(() => {
    expect(phase).toMatch(/^(source|recover)$/);
    expect(accounts.map(account => account.role)).toEqual(['admin', 'member']);
    expect(accounts[0].userId).not.toBe(accounts[1].userId);
    expect(baseline.itemId).toMatch(/^[0-9a-f]{32}$/);
});

test.afterAll(() => {
    if (phase === 'source' && Object.keys(baseline.ticks).length === accounts.length) {
        writeFileSync(positionFile, JSON.stringify(baseline), { mode: 0o600 });
    }
});

async function savedTicks(page: Page, token: string) {
    const response = await page.request.get(`/UserItems/${baseline.itemId}/UserData`, {
        headers: { Authorization: `MediaBrowser Client="tf-a2", Device="roundtrip", DeviceId="recovery-player-oracle", Version="1.0", Token="${token}"` }
    });
    expect(response.status(), 'read saved player data').toBe(200);
    const data = await response.json();
    expect(data.Played, 'the film is still in progress').toBe(false);
    return Number(data.PlaybackPositionTicks ?? 0);
}

async function directPlaySession(page: Page) {
    const sample = await samplePlayer(page);
    const path = new URL(sample.src, page.url()).pathname;
    const match = /^\/Playback\/Sessions\/([a-z0-9-]+)\/File$/i.exec(path);
    expect(match !== null, 'the fixture uses the direct-play session file').toBe(true);
    return { currentTime: sample.currentTime, path: `/Playback/Sessions/${match![1]}` };
}

for (const account of accounts) {
    const targetSeconds = seekSeconds[account.role];

    test(`${account.role} ${phase === 'source' ? 'saves' : 'resumes'} playback`, async ({ page }) => {
        const token = await signIn(page, account);
        if (phase === 'source') {
            expect(await savedTicks(page, token), 'fresh account/item position').toBe(0);
            await page.waitForURL('**/#/home**');
            const info = await (await page.request.get('/System/Info/Public')).json();
            await page.goto(`/web/#/details?id=${baseline.itemId}&serverId=${info.Id}`);
            await waitForIdle(page);
            await page.getByRole('button', { name: /^(Lire|Lecture|Play)$/i }).filter({ visible: true }).first().click();
            await waitForPlayback(page);
            const session = await directPlaySession(page);
            await page.locator('video').first().evaluate((element, seconds) => {
                (element as HTMLVideoElement).currentTime = seconds;
            }, targetSeconds);
            await page.waitForFunction(seconds => {
                const video = document.querySelector('video');
                return video && !video.seeking && !video.paused && video.currentTime >= seconds;
            }, targetSeconds);
            await page.locator('video').first().evaluate(element => (element as HTMLVideoElement).pause());

            // Leaving the player stops the active session and sends its final position.
            const [stopped] = await Promise.all([
                page.waitForResponse(response => response.request().method() === 'DELETE'
                    && new URL(response.url()).pathname === session.path),
                page.goBack()
            ]);
            expect(stopped.ok(), 'stop the playback session').toBe(true);
            await expect.poll(() => savedTicks(page, token), { message: 'a stopped position is saved' }).toBeGreaterThan(0);
            const position = await savedTicks(page, token);
            expect(Math.abs(position / ticksPerSecond - targetSeconds), 'saved position after stopping playback')
                .toBeLessThanOrEqual(5);
            baseline.ticks[account.role] = position;
        } else {
            const expected = baseline.ticks[account.role];
            expect(Math.abs(expected / ticksPerSecond - targetSeconds), 'source position for this account')
                .toBeLessThanOrEqual(5);
            expect(await savedTicks(page, token), 'exact position persisted across restore').toBe(expected);

            await openFromContinueWatching(page, baseline.itemId);
            await resumeControl(page).click();
            await waitForPlayback(page);
            const started = (await directPlaySession(page)).currentTime;
            expect(Math.abs(started - expected / ticksPerSecond), 'where the video actually started')
                .toBeLessThanOrEqual(4);
            await expect.poll(async () => (await samplePlayer(page)).currentTime, { message: 'video advances after resume' })
                .toBeGreaterThan(started + 1);
        }
    });
}
