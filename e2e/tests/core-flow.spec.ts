import { test, expect, Page, BrowserContext } from '@playwright/test';

/**
 * One continuous flow through the whole app, not independent isolated tests - signup produces a
 * tenant + logged-in session (access token in localStorage) that every later step depends on,
 * exactly like a real admin actually using SupportHub would. Mirrors the manual Playwright
 * verification run during development that found bugs #13 (no CORS policy) and #14 (ticket-detail
 * showed Reopen instead of Close for a Resolved ticket) - this suite exists so that class of
 * regression can't silently come back.
 *
 * Every test below shares one `page` (created once in beforeAll, not Playwright's default
 * per-test fixture) specifically so the session survives across tests - Playwright gives each
 * test its own fresh, storage-isolated browser context by default, which would otherwise log the
 * "creates a customer" test out before it ever got to run.
 */
test.describe.configure({ mode: 'serial' });

function unique(label: string): string {
  const suffix = `${Date.now().toString(36)}${Math.random().toString(36).slice(2, 6)}`;
  return `${label}-${suffix}`;
}

let context: BrowserContext;
let page: Page;
let ticketHref = '';

test.beforeAll(async ({ browser }) => {
  context = await browser.newContext();
  page = await context.newPage();
});

test.afterAll(async () => {
  await context.close();
});

test('signup creates a tenant + admin user and lands on /tickets', async () => {
  const slug = unique('acme');

  await page.goto('/signup');
  await page.fill('#tenantName', `Acme ${slug}`);
  await page.fill('#tenantSlug', slug);
  await page.fill('#firstName', 'Asha');
  await page.fill('#lastName', 'Kulkarni');
  await page.fill('#email', `admin@${slug}.test`);
  await page.fill('#password', 'Sup3rSecret!23');
  await page.click('button[type=submit]');

  await page.waitForURL('**/tickets');
  await expect(page).toHaveURL(/\/tickets$/);
});

test('creates a customer', async () => {
  await page.goto('/customers');
  await page.click('button:has-text("New customer")');
  await page.fill('#name', 'Rohan Gupta');
  await page.fill('#email', 'rohan.gupta@example.com');
  await page.click('button:has-text("Create customer")');

  await expect(page.locator('table tbody tr')).toHaveCount(1);
  await expect(page.locator('table tbody tr')).toContainText('Rohan Gupta');
});

test('creates a ticket, searches for it, and adds a comment', async () => {
  await page.goto('/tickets');
  await page.click('button:has-text("New ticket")');
  await page.selectOption('.create-form select', { index: 1 });
  await page.fill('input[name=subject]', 'Cannot log in to the portal');
  await page.fill('textarea[name=description]', 'User reports a 500 error on the login page.');
  await page.selectOption('select[name=priority]', 'High');
  await page.click('button:has-text("Create")');

  await expect(page.locator('table tbody tr')).toHaveCount(1);

  const searchBox = page.locator('.search-bar input');
  await searchBox.fill('Cannot log in');
  await expect(page.locator('table tbody tr')).toHaveCount(1);

  const href = await page.locator('table tbody tr:first-child a').getAttribute('href');
  expect(href).toBeTruthy();
  ticketHref = href!;

  await page.goto(ticketHref);
  await page.fill('textarea[name=commentBody]', 'Investigating now.');
  await page.click('button:has-text("Add comment")');
  await expect(page.locator('.comment')).toHaveCount(1);
});

/**
 * The exact regression that was bug #14: Ticket.Reopen() (the backend's own domain entity) only
 * accepts a Closed ticket, and Close() accepts Resolved too - so a Resolved ticket must offer
 * "Close", never "Reopen", or the request 409s. This walks the complete lifecycle and asserts the
 * correct action is visible at every single step, not just that the final status looks right.
 */
test('ticket status lifecycle: Open -> Resolved -> Closed -> Open, correct button at every step', async () => {
  await page.goto(ticketHref);

  await expect(page.locator('.badge').first()).toHaveText('Open');
  await expect(page.locator('button:has-text("Resolve")')).toBeVisible();
  await expect(page.locator('button:has-text("Reopen")')).toHaveCount(0);

  await page.click('button:has-text("Resolve")');
  await expect(page.locator('.badge').first()).toHaveText('Resolved');
  await expect(page.locator('button:has-text("Close")')).toBeVisible();
  await expect(page.locator('button:has-text("Reopen")')).toHaveCount(0);

  await page.click('button:has-text("Close")');
  await expect(page.locator('.badge').first()).toHaveText('Closed');
  await expect(page.locator('button:has-text("Reopen")')).toBeVisible();
  await expect(page.locator('button:has-text("Resolve")')).toHaveCount(0);
  await expect(page.locator('button:has-text("Close")')).toHaveCount(0);

  await page.click('button:has-text("Reopen")');
  await expect(page.locator('.badge').first()).toHaveText('Open');
});

test('downloads the PDF report via the authenticated blob-download path', async () => {
  await page.goto(ticketHref);
  const [download] = await Promise.all([
    page.waitForEvent('download'),
    page.click('button:has-text("Download PDF report")'),
  ]);
  expect(download.suggestedFilename()).toMatch(/report\.pdf$/);
});

test('billing page lists plans and honestly surfaces a non-connected Stripe account on checkout', async () => {
  await page.goto('/billing');
  await expect(page.locator('.plan-card')).not.toHaveCount(0);

  await page.fill('#billingEmail', 'billing@acme.test');
  await page.locator('.plan-card button:has-text("Subscribe")').first().click();

  await expect(page.locator('.form-error')).toContainText('Stripe');
});

test('logs out and redirects to /login', async () => {
  await page.goto('/tickets');
  await page.click('button:has-text("Log out")');
  await page.waitForURL('**/login');
  await expect(page).toHaveURL(/\/login$/);
});
