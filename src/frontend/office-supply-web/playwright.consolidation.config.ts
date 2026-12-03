import { defineConfig, devices } from '@playwright/test';

const baseURL = process.env['QLVPP_S48_LIVE_URL'];
if (baseURL !== 'https://localhost:17498') {
  throw new Error('The S4.8 live suite requires the isolated local HTTPS fixture.');
}

export default defineConfig({
  testDir: './live-e2e',
  testMatch: 'consolidation.spec.ts',
  outputDir: '../../../.local/s48-live-test-results',
  workers: 1,
  timeout: 90_000,
  use: {
    baseURL,
    ...devices['Desktop Chrome'],
    ignoreHTTPSErrors: true,
    timezoneId: 'Asia/Ho_Chi_Minh',
  },
});
