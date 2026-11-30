import { expect, test } from '@playwright/test';

const SLUG = 'io-github-modelcontextprotocol-time';
const API = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5080';

test('sign in through the dev IdP, browse servers and read the install URL', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();

  // Sign in as admin/admin through the development identity provider (Authorization Code + PKCE).
  await page.getByRole('button', { name: 'Sign in' }).first().click();
  await expect(page).toHaveURL(/\/sign-in/);
  await page.getByTestId('sign-in-dev').click();
  await page.waitForURL(/\/dev-idp\//);
  await page.locator('input[name="username"]').fill('admin');
  await page.locator('input[name="password"]').fill('admin');
  await page.getByRole('button', { name: 'Continue' }).click();

  // Back in the SPA, signed in, with admin navigation.
  await page.waitForURL((url) => url.origin === new URL(page.url()).origin && !url.pathname.startsWith('/auth/callback') && !url.pathname.includes('dev-idp'));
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

test('deep links render the SPA and unknown routes show the not-found page', async ({ page }) => {
  await page.goto(`/servers/${SLUG}?tab=install`);
  await expect(page.getByTestId('streamable-http-url')).toHaveText(`${API}/gateway/${SLUG}/mcp`);
  await page.goto('/definitely/not/a/page');
  await expect(page.getByText(/not found/i).first()).toBeVisible();
});

test('theme toggle switches data-theme', async ({ page }) => {
  await page.goto('/');
  const html = page.locator('html');
  const before = await html.getAttribute('data-theme');
  await page.getByTestId('theme-toggle').click();
  await expect(html).not.toHaveAttribute('data-theme', before ?? '');
});
