import { defineConfig } from '@playwright/test';

/**
 * baseURL points at whatever's actually running - the Angular dev server (localhost:4200, the
 * default, for local iteration against `ng serve` + `dotnet run`) or the docker-compose stack's
 * nginx frontend (localhost:8081, what CI actually runs this against - see
 * .github/workflows/ci-cd.yml's "e2e" job). Nothing about the spec itself changes between the
 * two - only which origin it's pointed at.
 */
export default defineConfig({
  testDir: './tests',
  fullyParallel: false,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? 'github' : 'list',
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:4200',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [{ name: 'chromium', use: { browserName: 'chromium' } }],
});
