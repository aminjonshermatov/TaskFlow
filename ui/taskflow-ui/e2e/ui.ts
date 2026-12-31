import { type Locator, type Page, expect } from '@playwright/test';

export type RetryReason = 'lost' | 'failed' | 'timed_out';

export interface JobInput {
  readonly command: string;
  readonly name?: string;
  readonly description?: string;
  readonly tags?: readonly string[];
  readonly startInSeconds?: number;
  readonly holdMinutes?: number;
  readonly priority?: 'low' | 'normal' | 'high';
  readonly atLeastOnce?: {
    readonly maxAttempts: number;
    readonly retryOn: readonly RetryReason[];
    readonly backoffSeconds: number;
  };
}

const REASONS: readonly RetryReason[] = ['lost', 'failed', 'timed_out'];
const JOB_URL = /\/jobs\/([0-9a-f-]{36})$/;

function localDateTime(date: Date): string {
  const pad = (value: number): string => String(value).padStart(2, '0');
  return `${String(date.getFullYear())}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`;
}

const field = (page: Page, name: string): Locator =>
  page.locator(`input[aria-describedby$="-${name}-errors"]`);

export async function createJob(page: Page, input: JobInput): Promise<string> {
  await page.goto('/jobs/new');
  await page.locator('.tf-code-editor .cm-content').fill(input.command);
  if (input.name !== undefined) {
    await field(page, 'name').fill(input.name);
  }
  if (input.description !== undefined) {
    await page.locator('textarea[aria-describedby$="-description-errors"]').fill(input.description);
  }
  for (const tag of input.tags ?? []) {
    const tags = page.locator('.tf-spec tf-job-tag-input input');
    await tags.fill(tag);
    await tags.press('Enter');
  }
  if (input.startInSeconds !== undefined) {
    await page.locator('input[type="radio"][value="at"]').check();
    const startAt = new Date(Date.now() + input.startInSeconds * 1_000);
    await page.locator('input[type="datetime-local"]').fill(localDateTime(startAt));
  }
  if (input.priority !== undefined) {
    await page.locator('.tf-spec tf-job-priority-select select').selectOption(input.priority);
  }
  if (input.holdMinutes !== undefined) {
    await page.locator('.tf-spec__check input').check();
    await field(page, 'holdMinutes').fill(String(input.holdMinutes));
  }
  if (input.atLeastOnce !== undefined) {
    const { maxAttempts, retryOn, backoffSeconds } = input.atLeastOnce;
    await page.locator('input[type="radio"][value="at-least-once"]').check();
    await field(page, 'maxAttempts').fill(String(maxAttempts));
    await field(page, 'backoffSeconds').fill(String(backoffSeconds));
    for (const reason of REASONS) {
      await page
        .locator('.tf-spec__reasons label', { has: page.locator('.tf-mono', { hasText: reason }) })
        .locator('input[type="checkbox"]')
        .setChecked(retryOn.includes(reason));
    }
  }
  await page.locator('.tf-new-job button[type="submit"]').click();
  await page.waitForURL(JOB_URL);
  const id = JOB_URL.exec(new URL(page.url()).pathname)?.[1];
  if (id === undefined) {
    throw new Error(`No job id in ${page.url()}`);
  }
  return id;
}

export const cardStatus = (page: Page): Locator =>
  page.locator('.tf-job-card__header tf-job-status-chip');

export const logLines = (page: Page): Locator => page.locator('.tf-log-terminal__text');

export const jobRow = (page: Page, id: string): Locator =>
  page.locator('tf-job-row', { has: page.locator(`a[href$="/jobs/${id}"]`) });

export async function confirmCancel(page: Page): Promise<void> {
  await page.locator('.tf-job-card__cancel').click();
  await page.getByRole('alertdialog').locator('button').last().click();
}

export async function expectStatus(
  status: Locator,
  value: string,
  timeout?: number,
): Promise<void> {
  await expect(status).toHaveAttribute('title', value, timeout === undefined ? {} : { timeout });
}

const MAX_SCROLL_STEPS = 500;

export interface CollectedLog {
  readonly lines: ReadonlySet<string>;
  readonly rows: number;
}

export async function scrollLogToTop(page: Page, firstLine: string): Promise<void> {
  const viewport = page.locator('.tf-log-terminal__viewport');
  await expect
    .poll(
      async () => {
        await viewport.evaluate((element) => {
          element.scrollTop = 0;
        });
        return logLines(page).first().textContent();
      },
      { timeout: 30_000 },
    )
    .toBe(firstLine);
}

export async function collectLog(page: Page): Promise<CollectedLog> {
  const viewport = page.locator('.tf-log-terminal__viewport');
  const lines = new Set<string>();
  for (let step = 0; ; step++) {
    if (step === MAX_SCROLL_STEPS) {
      throw new Error(`The log did not end after ${String(MAX_SCROLL_STEPS)} screens`);
    }
    for (const text of await logLines(page).allTextContents()) {
      lines.add(text);
    }
    const atEnd = await viewport.evaluate((element) => {
      const before = element.scrollTop;
      element.scrollTop = before + element.clientHeight;
      return element.scrollTop === before;
    });
    if (atEnd) {
      break;
    }
    await expect(logLines(page).first()).toBeVisible();
  }
  const rowHeight = await page
    .locator('.tf-log-terminal__row')
    .first()
    .evaluate((element) => element.getBoundingClientRect().height);
  const total = await page
    .locator('.tf-log-terminal__spacer-y')
    .evaluate((element) => element.getBoundingClientRect().height);
  return { lines, rows: Math.round(total / rowHeight) };
}

export const numberedLines = (prefix: string, count: number): string[] =>
  Array.from({ length: count }, (_, index) => `${prefix} ${String(index + 1)}`);
