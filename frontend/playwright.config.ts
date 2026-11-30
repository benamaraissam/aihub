import { defineConfig, devices } from '@playwright/test';

/**
 * Smoke tests against a running stack:
 *   backend  → http://127.0.0.1:5080 (dotnet run --project src/McpStore.Api)
 *   frontend → http://127.0.0.1:4200 (npm start; started automatically when not running)
 * Override the frontend with E2E_BASE_URL (e.g. the Docker image).
 */
const baseURL = process.env['E2E_BASE_URL'] ?? 'http://127.0.0.1:4200';

export default defineConfig({
  testDir: './e2e',
  timeout: 60_000,
  expect: { timeout: 15_000 },
  fullyParallel: false,
  forbidOnly: !!process.env['CI'],
  retries: process.env['CI'] ? 1 : 0,
  reporter: process.env['CI'] ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: process.env['E2E_BASE_URL']
    ? undefined
    : {
        command: 'npm start',
        url: baseURL,
        reuseExistingServer: true,
        timeout: 120_000,
      },
});
