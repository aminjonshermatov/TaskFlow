import { expect, test } from '@playwright/test';
import { cardStatus, createJob, expectStatus, jobRow, logLines } from './ui';

test('a new job runs, prints its output and appears in an open list without a reload', async ({
  page,
  context,
}) => {
  const list = await context.newPage();
  await list.goto('/jobs');
  await expect(list.locator('.tf-jobs__table')).toBeVisible();

  const id = await createJob(page, { command: 'echo hi' });

  await expectStatus(cardStatus(page), 'succeeded', 30_000);
  await expect(logLines(page).first()).toHaveText('hi');
  await expectStatus(jobRow(list, id).locator('tf-job-status-chip'), 'succeeded');
});
