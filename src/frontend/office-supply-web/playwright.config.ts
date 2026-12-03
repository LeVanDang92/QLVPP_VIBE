import { defineConfig, devices } from '@playwright/test';

const baseURL = 'http://localhost:4201';

export default defineConfig({
  testDir: './e2e',
  use: { baseURL, ...devices['Desktop Chrome'] },
  webServer: {
    command: 'npm start -- --port 4201 --proxy-config e2e/proxy.conf.json',
    url: baseURL,
    reuseExistingServer: false,
  },
});
