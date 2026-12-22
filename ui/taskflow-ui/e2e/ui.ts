import { type Locator, type Page, expect } from '@playwright/test';

export type RetryReason = 'lost' | 'failed' | 'timed_out';

export interface JobInput {
  readonly command: string;
  readonly startAt?: Date;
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

export async function createJob(page: Page, input: JobInput): Promise<string> {
  await page.goto('/jobs/new');
  await page.locator('.tf-code-editor .cm-content').fill(input.command);
  if (input.startAt !== undefined) {
    await page.locator('input[type="radio"][value="at"]').check();
    await page.locator('input[type="datetime-local"]').fill(localDateTime(input.startAt));
  }
  if (input.atLeastOnce !== undefined) {
    const { maxAttempts, retryOn, backoffSeconds } = input.atLeastOnce;
    await page.locator('input[type="radio"][value="at-least-once"]').check();
    const numbers = page.locator('.tf-spec__field input[type="number"]');
    await numbers.nth(1).fill(String(maxAttempts));
    await numbers.nth(2).fill(String(backoffSeconds));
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
