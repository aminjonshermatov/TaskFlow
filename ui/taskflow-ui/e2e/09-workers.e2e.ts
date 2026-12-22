import { expect, test } from '@playwright/test';
import { EXPECTED_WORKERS, docker, unpauseWorkers, workerContainers } from './stack';

const GONE_BUDGET_MS = 20_000;

test.afterEach(() => {
  unpauseWorkers();
});

test('a worker that stops sending heartbeats leaves the list within the budget', async ({
  page,
}) => {
  await page.goto('/workers');
  const rows = page.locator('.tf-workers__table tr[mat-row]');
  await expect(rows).toHaveCount(EXPECTED_WORKERS);

  const [victim] = workerContainers();
  if (victim === undefined) {
    throw new Error('No worker containers found');
  }
  docker('pause', victim);
  await expect(rows).toHaveCount(EXPECTED_WORKERS - 1, { timeout: GONE_BUDGET_MS });

  docker('unpause', victim);
  await expect(rows).toHaveCount(EXPECTED_WORKERS, { timeout: 30_000 });
});
