import { expect, test } from '@playwright/test';
import { cardStatus, confirmCancel, createJob, expectStatus } from './ui';

test('a scheduled job is canceled before it starts and has no attempts', async ({ page }) => {
  await createJob(page, { command: 'echo never', startAt: new Date(Date.now() + 60_000) });
  await expectStatus(cardStatus(page), 'scheduled');

  await confirmCancel(page);

  await expectStatus(cardStatus(page), 'canceled');
  await expect(page.locator('tf-job-attempt-row')).toHaveCount(0);
  await expect(page.locator('.tf-job-card__hint--no-attempts')).toBeVisible();
});
