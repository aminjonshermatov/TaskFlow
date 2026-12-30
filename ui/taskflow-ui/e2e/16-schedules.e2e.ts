import { expect, test } from '@playwright/test';
import { API_URL } from './stack';
import { jobRow } from './ui';

test('an every-minute schedule fires once, links its job and the job links back', async ({
  page,
  request,
}) => {
  test.setTimeout(180_000);
  const name = `e2e-schedule-${String(Date.now())}`;

  await page.goto('/schedules/new');
  const cron = page.locator('.tf-schedule-form__field--cron input');
  await cron.fill('* * * *');
  await expect(page.locator('.tf-schedule-form__error--cron')).toBeVisible();
  await expect(cron).toHaveAttribute('aria-invalid', 'true');

  await cron.fill('* * * * *');
  await expect(page.locator('.tf-schedule-form__fires li')).toHaveCount(5);
  await page.locator('.tf-schedule-form__schedule input[type="text"]').first().fill(name);
  await page.locator('.tf-code-editor .cm-content').fill('echo scheduled');
  await page.locator('.tf-schedule-form__save').click();

  await expect(page).toHaveURL(/\/schedules\/[0-9a-f-]{36}$/);
  const scheduleId = page.url().split('/').at(-1) ?? '';
  try {
    const created = page.locator('.tf-schedule__outcome--created').first();
    await expect(created).toBeVisible({ timeout: 90_000 });
    const jobLink = page.locator('.tf-schedule__launch a').first();
    const jobId = (await jobLink.getAttribute('href'))?.split('/').at(-1) ?? '';

    await page.goto('/jobs');
    await expect(jobRow(page, jobId)).toBeVisible();

    await page.goto(`/jobs/${jobId}`);
    await expect(page.locator('.tf-job-card__trigger')).toHaveAttribute(
      'href',
      new RegExp(`/schedules/${scheduleId}$`),
    );
  } finally {
    await request.delete(`${API_URL}/api/triggers/${scheduleId}`);
  }
});
