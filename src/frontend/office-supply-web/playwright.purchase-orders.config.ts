import { defineConfig, devices } from '@playwright/test';

const baseURL = process.env['QLVPP_S59_LIVE_URL'];
if (baseURL !== 'https://localhost:17559')
  throw new Error('S5.9 requires the isolated localhost HTTPS fixture.');

export default defineConfig({
  testDir: './live-e2e',
  testMatch: 'purchase-orders.spec.ts',
  outputDir: '../../../.local/s59-live-test-results',
  workers: 1,
  timeout: 150_000,
  use: {
    ...devices['Desktop Chrome'],
    baseURL,
    ignoreHTTPSErrors: true,
    timezoneId: 'America/Los_Angeles',
    actionTimeout: 15_000,
  },
});
