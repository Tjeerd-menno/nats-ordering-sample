import { defineConfig } from '@playwright/test'

// Runs against the stack started by the AppHost; it does not start anything itself.
export default defineConfig({
  timeout: 45_000,
  expect: { timeout: 15_000 },
  fullyParallel: true,
  reporter: 'list',
  use: { trace: 'retain-on-failure', screenshot: 'only-on-failure', viewport: { width: 1360, height: 900 } },
})
