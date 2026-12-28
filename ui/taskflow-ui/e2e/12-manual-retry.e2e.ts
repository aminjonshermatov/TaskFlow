import { type Page, expect, test } from '@playwright/test';
import { API_URL } from './stack';
import { cardStatus, createJob, expectStatus } from './ui';

const TIMEOUT_SECONDS = 60;
const FAILS_FIRST_ATTEMPT = 'test "$TASKFLOW_ATTEMPT" -gt 1';

async function confirmRetry(page: Page, alsoFinished = false): Promise<void> {
  await page.locator('.tf-job-card__retry').click();
  if (alsoFinished) {
    await page.locator('.tf-retry-dialog__all input').check();
  }
  await page.locator('.tf-retry-dialog__confirm').click();
}

test('a failed job is retried from its card and gets exactly one more attempt', async ({
  page,
}) => {
  await createJob(page, { command: FAILS_FIRST_ATTEMPT });
  await expectStatus(cardStatus(page), 'failed', 30_000);

  await confirmRetry(page);

  await expectStatus(cardStatus(page), 'succeeded', 30_000);
  await expect(page.locator('tf-job-attempt-row')).toHaveCount(2);
  await expect(page.locator('.tf-job-card__retry')).toHaveCount(0);
});

test('a retried run task brings its skipped child back and the failed run succeeds', async ({
  page,
  request,
}) => {
  const task = (key: string, command: string, extra: object = {}) => ({
    key,
    command,
    timeoutSeconds: TIMEOUT_SECONDS,
    ...extra,
  });
  const response = await request.post(`${API_URL}/api/runs`, {
    data: {
      name: `e2e-retry-${String(Date.now())}`,
      tasks: [
        task('test', FAILS_FIRST_ATTEMPT),
        task('deploy', 'echo deploy', { dependsOn: ['test'] }),
        task('report', 'echo report', { dependsOn: ['test'], triggerRule: 'all_done' }),
      ],
    },
  });
  expect(response.status()).toBe(201);
  const runId = ((await response.json()) as { id: string }).id;

  await page.goto(`/runs/${runId}`);
  const node = (taskName: string) =>
    page.locator('tf-run-graph g[role="button"]', {
      has: page.locator(`title:text-matches("^${taskName}( —|$)")`),
    });
  const runStatus = page.locator('.tf-run-details__header tf-job-status-chip');
  await expect(node('deploy')).toHaveClass(/tf-run-graph__node--upstream_failed/, {
    timeout: 30_000,
  });
  await expectStatus(runStatus, 'failed', 30_000);

  await node('test').click();
  await page.locator('.tf-run-graph__fullscreen').click();
  await expect(page.locator('.tf-run-details__body--expanded')).toBeVisible();
  await confirmRetry(page);

  await expect(node('test')).toHaveClass(/tf-run-graph__node--succeeded/, { timeout: 30_000 });
  await expect(node('deploy')).toHaveClass(/tf-run-graph__node--succeeded/, { timeout: 30_000 });
  await expect(node('report')).toHaveClass(/tf-run-graph__node--succeeded/);
  await expectStatus(runStatus, 'succeeded', 30_000);
  await page.locator('.tf-run-graph__fullscreen').click();
  await expect(page.locator('.tf-run-details__body--expanded')).toHaveCount(0);
});
