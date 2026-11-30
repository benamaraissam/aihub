import { expect, Page, test } from '@playwright/test';

const SLUG = 'io-github-modelcontextprotocol-time';
const API = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5080';

/** Signs in through the development provider from the login page (the app redirects there when signed out). */
async function signIn(page: Page, path = '/'): Promise<void> {
  await page.goto(path);
  await expect(page).toHaveURL(/\/login/);
  await expect(page.getByRole('heading', { name: 'Welcome back' })).toBeVisible();
  await page.getByTestId('sign-in-dev').click();
  await page.waitForURL(/\/dev-idp\//);
  await page.locator('input[name="username"]').fill('admin');
  await page.locator('input[name="password"]').fill('admin');
  await page.getByRole('button', { name: 'Continue' }).click();
  await page.waitForURL((url) => !url.pathname.startsWith('/auth/callback') && !url.pathname.startsWith('/login') && !url.pathname.includes('dev-idp'));
}

test('signed-out users land on the login page, sign in and browse servers', async ({ page }) => {
  await signIn(page);

  // Signed in, inside the app shell, with admin navigation.
  await expect(page.getByTestId('sidebar-user')).toContainText(/admin/i);
  await expect(page.getByRole('link', { name: 'Administration' })).toBeVisible();

  // Browse the catalogue and open "Time & Timezones".
  await page.getByRole('link', { name: 'Servers', exact: true }).click();
  await expect(page).toHaveURL(/\/servers$/);
  await page.getByRole('link', { name: /Time & Timezones/ }).first().click();
  await expect(page).toHaveURL(new RegExp(`/servers/${SLUG}`));
  await expect(page.getByRole('heading', { level: 1, name: 'Time & Timezones' })).toBeVisible();

  // The Install tab leads with the gateway's Streamable HTTP endpoint.
  await page.getByRole('tab', { name: /Install/ }).click();
  await expect(page.getByTestId('streamable-http-url')).toHaveText(`${API}/gateway/${SLUG}/mcp`);
});

test('deep links survive the login redirect and unknown routes show the not-found page', async ({ page }) => {
  await signIn(page, `/servers/${SLUG}?tab=install`);
  await expect(page.getByTestId('streamable-http-url')).toHaveText(`${API}/gateway/${SLUG}/mcp`);
  await page.goto('/definitely/not/a/page');
  await expect(page.getByText(/not found/i).first()).toBeVisible();
});

test('sign out shows the signing-out screen and returns to login', async ({ page }) => {
  await signIn(page);
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page.getByRole('heading', { name: 'Signing Out' })).toBeVisible();
  await expect(page).toHaveURL(/\/login/);
  await page.goto('/dashboard');
  await expect(page).toHaveURL(/\/login\?returnUrl=%2Fdashboard/);
});

test('theme toggle switches data-theme', async ({ page }) => {
  await signIn(page);
  const html = page.locator('html');
  const before = await html.getAttribute('data-theme');
  await page.getByTestId('theme-toggle').click();
  await expect(html).not.toHaveAttribute('data-theme', before ?? '');
});
