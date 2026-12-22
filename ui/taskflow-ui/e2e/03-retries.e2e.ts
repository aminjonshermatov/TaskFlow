import { expect, test } from '@playwright/test';
import { cardStatus, createJob, expectStatus } from './ui';

test('at-least-once retries a failed command and keeps both attempts', async ({ page }) => {
  await createJob(page, {
    command: 'echo attempt; exit 1',
    atLeastOnce: { maxAttempts: 2, retryOn: ['failed'], backoffSeconds: 0 },
  });

  await expectStatus(cardStatus(page), 'failed', 60_000);
  await expect(page.locator('tf-job-attempt-row')).toHaveCount(2);
  await expect(page.locator('.tf-log-terminal [role="tab"]')).toHaveCount(2);
});
