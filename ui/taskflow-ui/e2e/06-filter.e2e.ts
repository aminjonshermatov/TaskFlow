import { expect, test } from '@playwright/test';
import { cardStatus, createJob, expectStatus, jobRow } from './ui';

test('the list filters by status and keeps the filter in the address', async ({
  page,
  context,
}) => {
  const id = await createJob(page, { command: 'exit 3' });
  await expectStatus(cardStatus(page), 'failed', 30_000);

  await page.goto('/jobs');
  await page.locator('.tf-jobs__chip[data-status="failed"]').click();
  await expect(page).toHaveURL(/[?&]status=failed\b/);
  await expect(jobRow(page, id)).toBeVisible();
  const statuses = await page
    .locator('tf-job-row tf-job-status-chip')
    .evaluateAll((chips) => chips.map((chip) => chip.getAttribute('title')));
  expect(new Set(statuses)).toEqual(new Set(['failed']));

  const shared = await context.newPage();
  await shared.goto('/jobs?status=failed');
  await expect(shared.locator('.tf-jobs__chip[data-status="failed"]')).toHaveAttribute(
    'aria-pressed',
    'true',
  );
  await expect(jobRow(shared, id)).toBeVisible();
});
