import { expect, test } from '@playwright/test';
import { cardStatus, createJob, expectStatus, jobRow } from './ui';

test('a job with a name, description and tags is found by tag and by search, and clones with them', async ({
  page,
}) => {
  const marker = Math.random().toString(36).slice(2, 10);
  const tag = `e2e-${marker}`;
  const id = await createJob(page, {
    command: 'echo tagged',
    name: `Nightly ${marker}`,
    description: 'line one\nline two',
    tags: [tag.toUpperCase(), 'e2e'],
  });
  await expectStatus(cardStatus(page), 'succeeded', 30_000);

  await expect(page.locator('.tf-job-details__name')).toHaveText(`Nightly ${marker}`);
  await expect(page.locator('.tf-job-card__description')).toHaveText('line one\nline two');
  await expect(page.locator('.tf-job-card__tag')).toHaveText([tag, 'e2e']);

  await page.locator('.tf-job-card__tag', { hasText: tag }).click();
  await expect(page).toHaveURL(new RegExp(`/jobs\\?tag=${tag}$`));
  await expect(page.locator('tf-job-row')).toHaveCount(1);
  await expect(jobRow(page, id)).toBeVisible();

  await page.goto('/jobs');
  await page.locator('.tf-jobs__search').fill(`NIGHTLY ${marker}`);
  await expect(page).toHaveURL(new RegExp(`[?&]q=NIGHTLY(%20|\\+)${marker}`));
  await expect(page.locator('tf-job-row')).toHaveCount(1);
  await expect(jobRow(page, id)).toBeVisible();

  await page.goto(`/jobs/new?from=${id}`);
  await expect(page.locator('input[aria-describedby$="-name-errors"]')).toHaveValue(
    `Nightly ${marker}`,
  );
  await expect(page.locator('textarea[aria-describedby$="-description-errors"]')).toHaveValue(
    'line one\nline two',
  );
  await expect(page.locator('.tf-spec .tf-job-tag-input__chip')).toHaveCount(2);
});
