import { defineConfig, devices } from '@playwright/test';

const baseURL = process.env['QLVPP_S54_LIVE_URL'];
if (baseURL !== 'https://localhost:17549') {
  throw new Error('The S5.4 suite requires the isolated local HTTPS fixture.');
}

export default defineConfig({
  testDir: './live-e2e',
  testMatch: 'quotation-prices.spec.ts',
  outputDir: '../../../.local/s54-live-test-results',
  workers: 1,
  timeout: 120_000,
  use: {
    baseURL,
    actionTimeout: 12_000,
    ...devices['Desktop Chrome'],
    ignoreHTTPSErrors: true,
    timezoneId: 'America/Los_Angeles',
  },
});
