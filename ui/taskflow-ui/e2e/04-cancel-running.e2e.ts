import { expect, test } from '@playwright/test';
import { cardStatus, confirmCancel, createJob, expectStatus } from './ui';

const CANCEL_BUDGET_MS = 2_000;

test('a running job is canceled within the budget and the button goes away', async ({ page }) => {
  await createJob(page, { command: 'sleep 60' });
  await expectStatus(cardStatus(page), 'running', 30_000);

  await confirmCancel(page);

  await expectStatus(cardStatus(page), 'canceled', CANCEL_BUDGET_MS);
  await expect(page.locator('.tf-job-card__cancel')).toHaveCount(0);
});
