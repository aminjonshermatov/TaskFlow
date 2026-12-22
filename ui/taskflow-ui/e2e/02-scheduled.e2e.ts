import { expect, test } from '@playwright/test';
import { cardStatus, createJob, expectStatus } from './ui';

test('a job with startAt waits, then runs and finishes on the same page', async ({ page }) => {
  const id = await createJob(page, {
    command: 'sleep 3; echo done',
    startAt: new Date(Date.now() + 10_000),
  });
  await page.evaluate(() => {
    (window as unknown as { e2eMarker: string }).e2eMarker = 'same page';
  });

  await expectStatus(cardStatus(page), 'scheduled');
  await expectStatus(cardStatus(page), 'running', 30_000);
  await expectStatus(cardStatus(page), 'succeeded', 30_000);

  expect(page.url()).toContain(id);
  expect(await page.evaluate(() => (window as unknown as { e2eMarker?: string }).e2eMarker)).toBe(
    'same page',
  );
});
