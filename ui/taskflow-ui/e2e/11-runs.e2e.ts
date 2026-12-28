import { expect, test } from '@playwright/test';
import { API_URL } from './stack';
import { cardStatus, expectStatus } from './ui';

const TIMEOUT_SECONDS = 60;

test('a run is listed, drawn as a graph that follows its tasks live, and links both ways with jobs', async ({
  page,
  request,
}) => {
  const name = `e2e-run-${String(Date.now())}`;
  const task = (key: string, command: string, extra: object = {}) => ({
    key,
    command,
    timeoutSeconds: TIMEOUT_SECONDS,
    ...extra,
  });
  const response = await request.post(`${API_URL}/api/runs`, {
    data: {
      name,
      tasks: [
        task('fetch', 'sleep 2'),
        task('test', 'sleep 1; exit 1', { dependsOn: ['fetch'] }),
        task('deploy', 'echo deploy', { dependsOn: ['test'] }),
        task('report', 'echo report', { dependsOn: ['test'], triggerRule: 'all_done' }),
      ],
    },
  });
  expect(response.status()).toBe(201);
  const runId = ((await response.json()) as { id: string }).id;

  await page.goto('/runs');
  const link = page.locator('.tf-runs__name a', { hasText: name });
  await expect(link).toBeVisible();
  await link.click();
  await page.waitForURL(new RegExp(`/runs/${runId}$`));

  const node = (taskName: string) =>
    page.locator('tf-run-graph g[role="button"]', {
      has: page.locator(`title:text-matches("^${taskName}( —|$)")`),
    });
  await expect(page.locator('tf-run-graph g[role="button"]')).toHaveCount(4);
  await expect(page.locator('.tf-run-graph__edge')).toHaveCount(3);
  await expect(node('test')).toHaveClass(/tf-run-graph__node--failed/, { timeout: 30_000 });
  await expect(node('deploy')).toHaveClass(/tf-run-graph__node--upstream_failed/);
  await expect(node('report')).toHaveClass(/tf-run-graph__node--succeeded/, { timeout: 30_000 });
  await expectStatus(page.locator('.tf-run-details__header tf-job-status-chip'), 'failed', 30_000);

  const canvas = page.locator('.tf-run-graph__canvas');
  const fitted = await canvas.getAttribute('viewBox');
  await page.locator('.tf-run-graph__zoom-in').click();
  await page.locator('.tf-run-graph__zoom-in').click();
  await expect(canvas).not.toHaveAttribute('viewBox', fitted ?? '');
  await page.locator('.tf-run-graph__fit').click();
  await expect(canvas).toHaveAttribute('viewBox', fitted ?? '');

  await node('test').click();
  await expect(page).toHaveURL(/[?&]task=/);
  await expect(node('test')).toHaveClass(/tf-run-graph__node--selected/);
  await expectStatus(cardStatus(page), 'failed');
  await expect(page.locator('.tf-run-details__panel .tf-job-card__run')).toHaveCount(0);

  await node('deploy').click();
  await expect(page.locator('.tf-run-task-deps__why--skipped')).toBeVisible();
  const marked = page.locator('.tf-run-task-deps__task--marked');
  await expect(marked).toHaveCount(1);
  await expect(marked.locator('tf-job-status-chip')).toHaveAttribute('title', 'failed');
  await node('report').click();
  await expect(page.locator('.tf-run-task-deps__why')).toHaveCount(0);
  await expect(node('report').locator('title')).toContainText('report —');

  await page.goto('/jobs');
  await expect(page.locator('.tf-job-row__run')).toHaveCount(0);
  await page.locator('.tf-jobs__chip--tasks').click();
  await expect(page).toHaveURL(/[?&]tasks=1/);
  const runLinks = page.locator(`.tf-job-row__run[href*="/runs/${runId}"]`);
  await expect(runLinks).toHaveCount(4);
  await runLinks.first().click();
  await page.waitForURL(new RegExp(`/runs/${runId}\\?task=`));
});
