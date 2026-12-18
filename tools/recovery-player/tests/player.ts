import { expect, type Page } from '@playwright/test';

export type Account = { role: string; user: string; password: string; userId: string };

const visible = (page: Page, selector: string) => page.locator(selector).filter({ visible: true }).first();

export async function waitForIdle(page: Page) {
    await expect(page.locator('.docspinner.mdlSpinnerActive')).toHaveCount(0, { timeout: 60_000 });
}

export async function signIn(page: Page, account: Account) {
    await page.goto('/web/#/login');
    const updateNeeded = page.getByText(/Mise à jour requise|Server Update Needed/i);
    const form = page.locator('#txtManualName');
    await expect(updateNeeded.or(form.or(page.locator('.btnManual'))).first()).toBeAttached({ timeout: 60_000 });
    expect(await updateNeeded.count(), 'Web client refuses this server version (ServerUpdateNeeded)').toBe(0);
    await waitForIdle(page);
    if (!(await visible(page, '#txtManualName').isVisible())) {
        await visible(page, '.btnManual').click();
    }
    await visible(page, '#txtManualName').fill(account.user);
    await visible(page, '#txtManualPassword').fill(account.password);
    const authenticated = page.waitForResponse(r => /\/Users\/AuthenticateByName/i.test(r.url()));
    await visible(page, '.manualLoginForm button[type=submit]').click();
    const response = await authenticated;
    expect(response.status(), 'sign-in').toBe(200);
    const body = await response.json();
    expect(body.User.Id, 'signed in as the expected account').toBe(account.userId);
    return body.AccessToken as string;
}

export async function openFromContinueWatching(page: Page, itemId: string) {
    const shelf = page.locator('section')
        .filter({ has: page.getByRole('heading', { name: /^(Continuer de regarder|Continue Watching)$/i }) })
        .first();
    await expect(shelf, 'Continue Watching shelf').toBeVisible({ timeout: 60_000 });
    const card = shelf.locator(`a[href*="id=${itemId}"]`).first();
    await expect(card, 'expected item on the shelf').toBeVisible();
    await card.click();
    await page.waitForURL(new RegExp(`id=${itemId}`), { timeout: 60_000 });
    await waitForIdle(page);
}

export function resumeControl(page: Page) {
    return page.getByRole('button', { name: /^(Reprendre|Resume)/i }).filter({ visible: true }).first();
}

export async function waitForPlayback(page: Page) {
    await expect(page.locator('video').first()).toBeAttached({ timeout: 60_000 });
    await page.waitForFunction(() => {
        const video = document.querySelector('video');
        return video && !video.paused && video.readyState >= 3 && video.currentTime > 0;
    }, undefined, { timeout: 90_000 });
}

export function samplePlayer(page: Page) {
    return page.locator('video').first().evaluate(element => {
        const video = element as HTMLVideoElement;
        return { currentTime: video.currentTime, src: video.currentSrc };
    });
}
