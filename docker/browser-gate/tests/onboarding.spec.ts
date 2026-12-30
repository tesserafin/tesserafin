import { expect, test, type Locator, type Page } from '@playwright/test';

/**
 * Real-browser first-run onboarding gate for the distributable Tesserafin image.
 *
 * WHY THIS EXISTS
 *
 *   The A3 install validation was false-green: `docker/compose-smoke.sh` polled
 *   `/System/Info/Public` and concluded the install worked, while the published
 *   image actually ran with `--nowebclient` and served the Swagger API docs at
 *   `/`. API reachability is not browser-installability (#115, blocking #89).
 *
 * WHAT IS DELIBERATELY NOT DONE HERE
 *
 *   Onboarding is NEVER driven through the `/Startup/*` API. Doing so would
 *   re-create exactly the class of false-green this gate exists to kill: those
 *   calls succeed against an image with no web client at all. Every step below
 *   goes through the rendered UI of the bundled bundle. The only direct HTTP
 *   calls are read-only assertions about what the server serves.
 *
 * PRECONDITION
 *
 *   The target container was started on pristine `/config` and `/data` and has
 *   NOT been pre-seeded. `docker/browser-onboarding.sh` guarantees that and
 *   asserts `StartupWizardCompleted === false` before this file runs.
 */

const ADMIN_USER = process.env.TESSERAFIN_ADMIN_USER || 'tesserafin-gate-admin';
const ADMIN_PASSWORD = process.env.TESSERAFIN_ADMIN_PASSWORD || 'Gate-Onboarding-Passw0rd!';
const SERVER_NAME = process.env.TESSERAFIN_SERVER_NAME || 'Tesserafin Gate Server';
const MEDIA_PATH = process.env.TESSERAFIN_MEDIA_PATH || '/media';

/** Prefer the visible instance when several retained views match a selector. */
const visible = (page: Page, selector: string) =>
    page.locator(selector).filter({ visible: true }).first();

/** The steps of the wizard, in order: `src/apps/wizard/routes/steps.ts` of the web client. */
type Step = 'start' | 'user' | 'library' | 'posters' | 'packs' | 'remoteaccess' | 'finish';

/** Waits for a step and gives its page: the former one can still be there for a moment. */
async function openedStep(page: Page, step: Step) {
    await page.waitForURL(new RegExp(`/wizard/${step}`), { timeout: 60_000 });
    const shown = page.locator(`#wizard${step[0].toUpperCase()}${step.slice(1)}Page`);
    await expect(shown).toBeVisible({ timeout: 60_000 });
    return shown;
}

/** Leaves a step by its only submit button. */
const submit = (step: Locator) => step.locator('button[type="submit"]').click();

/** Fills a field, and proves that no answer of the server replaced the value. */
async function settledFill(field: Locator, value: string) {
    await expect(field).toBeVisible();
    await field.page().waitForLoadState('networkidle');
    await field.fill(value);
    await expect(field).toHaveValue(value);
}

/**
 * Reads /System/Info/Public with case-insensitive keys.
 *
 * The startup SetupServer answers in camelCase ("startupWizardCompleted") while
 * the running server answers in PascalCase ("StartupWizardCompleted"). A
 * case-sensitive read would return undefined against one of them, which is
 * falsy — i.e. it would silently look like "onboarding not complete" and could
 * mask a real regression.
 */
async function publicSystemInfo(baseURL: string) {
    const response = await fetch(new URL('/System/Info/Public', baseURL));
    expect(response.ok, `/System/Info/Public returned ${response.status}`).toBe(true);
    const raw = (await response.json()) as Record<string, unknown>;
    const info: Record<string, unknown> = {};
    for (const [key, value] of Object.entries(raw)) info[key.toLowerCase()] = value;
    return {
        wizardCompleted: info.startupwizardcompleted,
        serverName: info.servername,
        productName: info.productname,
        version: info.version
    };
}

test.describe.serial('first-run onboarding through the browser', () => {
    test('the server serves the web client, not API documentation', async ({ page, baseURL }) => {
        // `/` is a 302 from BaseUrlRedirectionMiddleware to `/web/` — that hop is
        // the fix (with `--nowebclient` the same middleware sends `/` to
        // `/api-docs/swagger`). Playwright follows it, so the assertions below
        // describe the final document.
        const response = await page.goto('/');
        expect(response, 'no response for /').not.toBeNull();
        expect(response!.status(), '/ did not resolve to 200').toBe(200);

        const contentType = response!.headers()['content-type'] || '';
        expect(contentType, `/ content-type was "${contentType}"`).toContain('text/html');

        expect(page.url(), '/ did not land on the web client').toContain('/web/');
        expect(page.url(), '/ landed on the API documentation').not.toContain('api-docs');

        const html = await page.content();
        expect(html, 'the served document looks like Swagger/ReDoc API documentation')
            .not.toMatch(/swagger-ui|redoc|Tesserafin API<\/title>/i);
        await expect(page).toHaveTitle(/tesserafin/i);
    });

    test('a pristine server presents the real first-run wizard', async ({ page, baseURL }) => {
        const info = await publicSystemInfo(baseURL!);
        expect(info.wizardCompleted, 'the server was already onboarded before the browser ran')
            .toBeFalsy();

        await page.goto('/');
        // ConnectionRequired bounces an un-onboarded server to the wizard.
        const start = await openedStep(page, 'start');
        await expect(start.locator('#txtServerName')).toBeVisible();
    });

    test('the onboarding path is reached and no Update Required surface is rendered', async ({ page, baseURL }) => {
        // Regression guard for tesserafin/tesserafin-web#65. The web client used to take
        // its minimum server version from `@jellyfin/sdk/lib/versions` ('10.10.0'), so a Tesserafin
        // server reporting 1.0.0 resolved to `ConnectionState.ServerUpdateNeeded` and
        // `ConnectionErrorPage` rendered `#connectionErrorPage` with the `Update Required` heading
        // instead of the wizard. The candidate image 1.0.0-dev.965fadf37e20 failed A3 and A7 that
        // way. The wizard assertions above would also have caught it, but only implicitly; this
        // test names both halves of the contract explicitly.
        const info = await publicSystemInfo(baseURL!);
        expect(info.wizardCompleted, 'the server was already onboarded before this test ran')
            .toBeFalsy();
        expect(info.version, 'the server did not report a version').toBeTruthy();

        await page.goto('/');

        // Half 1 — the onboarding path was reached.
        await openedStep(page, 'start');

        // Half 2 — the ServerUpdateNeeded surface was not rendered.
        await expect(
            page.locator('#connectionErrorPage'),
            `the connection error page was rendered against a server reporting ${info.version}`
        ).toHaveCount(0);
        const body = (await page.locator('body').innerText()).toLowerCase();
        expect(body, 'the browser rendered the "Update Required" surface')
            .not.toContain('update required');
        expect(body, 'the browser rendered the ServerUpdateNeeded message')
            .not.toContain('this server needs to be updated');
    });

    test('the browser can complete onboarding end to end', async ({ page, baseURL }) => {
        await page.goto('/');

        const start = await openedStep(page, 'start');
        await settledFill(start.locator('#txtServerName'), SERVER_NAME);
        await submit(start);

        const user = await openedStep(page, 'user');
        await settledFill(user.locator('#txtUsername'), ADMIN_USER);
        await settledFill(user.locator('#txtManualPassword'), ADMIN_PASSWORD);
        await settledFill(user.locator('#txtPasswordConfirm'), ADMIN_PASSWORD);
        await submit(user);

        // A library of films over the read-only mount
        const library = await openedStep(page, 'library');
        await library.locator('#addLibrary').click();
        const dialog = page.getByRole('dialog');
        await settledFill(dialog.locator('#txtLibraryName'), 'Gate Movies');
        await dialog.locator('.btnAddFolder').click();
        await settledFill(dialog.locator('#txtFolderPath'), MEDIA_PATH);
        await dialog.getByRole('button', { name: 'Open', exact: true }).click();
        await dialog.getByRole('button', { name: 'Choose this folder' }).click();
        await expect(dialog).toContainText(MEDIA_PATH);
        await dialog.locator('button[type="submit"]').click();
        await expect(library.locator('.wizardLibraries')).toContainText('Gate Movies', { timeout: 60_000 });
        await expect(library.locator('.wizardLibraries')).toContainText(MEDIA_PATH);
        await submit(library);

        // No key for the posters and no content pack: both can wait
        await submit(await openedStep(page, 'posters'));
        await submit(await openedStep(page, 'packs'));
        await submit(await openedStep(page, 'remoteaccess'));
        await submit(await openedStep(page, 'finish'));

        // Completing the wizard bounces to the login page of the now-onboarded server.
        await page.waitForURL(/\/login|\/home/, { timeout: 90_000 });

        const info = await publicSystemInfo(baseURL!);
        expect(info.wizardCompleted, 'the server does not report onboarding as complete')
            .toBe(true);
        expect(info.serverName).toBe(SERVER_NAME);
    });

    test('the onboarded server serves the sign-in page and the created account works', async ({
        page,
        baseURL
    }) => {
        // The web client must still be the thing served after onboarding, and it
        // must reflect the state the browser just created.
        await page.goto('/');
        await page.waitForURL(/\/login/, { timeout: 60_000 });
        await expect(visible(page, '#txtManualName')).toBeVisible();
        await expect(page).toHaveTitle(/tesserafin/i);
        // The server name set during onboarding is asserted from
        // /System/Info/Public in the previous test; the header renders it
        // asynchronously and is not a dependable signal here.

        // The credentials were created THROUGH THE WIZARD UI in the previous
        // test; this only checks that the resulting account is usable. Driving
        // the sign-in form itself proved flaky against the retained-view manager
        // and would add no coverage of the packaging defect this gate exists for,
        // so it is verified at the API instead — deliberately, and only for
        // verification. No part of ONBOARDING is done through the API.
        const response = await fetch(new URL('/Users/AuthenticateByName', baseURL!), {
            method: 'POST',
            headers: {
                'Content-Type': 'application/json',
                Authorization:
                    'MediaBrowser Client="tesserafin-browser-gate", Device="gate", DeviceId="tesserafin-browser-gate", Version="1.0.0"'
            },
            body: JSON.stringify({ Username: ADMIN_USER, Pw: ADMIN_PASSWORD })
        });
        expect(
            response.status,
            `authenticating the browser-created admin returned ${response.status}`
        ).toBe(200);
        const session = (await response.json()) as Record<string, unknown>;
        expect(session.AccessToken, 'no access token for the browser-created admin').toBeTruthy();
    });
});
