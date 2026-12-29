import { randomBytes } from 'node:crypto';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test } from '@playwright/test';
import { addResource, untar } from './resources';
import { cardStatus, expectStatus } from './ui';

let dir: string;

test.beforeAll(() => {
  dir = mkdtempSync(join(tmpdir(), 'taskflow-e2e-job-resources-'));
});

test.afterAll(() => {
  rmSync(dir, { recursive: true, force: true });
});

test('an uploaded file becomes an input, the job copies it to an output, and the output downloads with the same content', async ({
  page,
}) => {
  const name = `input-${String(Date.now())}.txt`;
  const content = `${randomBytes(32).toString('hex')}\n`;
  const path = join(dir, name);
  writeFileSync(path, content);

  await addResource(page, { files: [path] });
  await expect(
    page.locator('.tf-resources__row', { hasText: name }).locator('.tf-resources__status--ready'),
  ).toBeVisible({ timeout: 30_000 });

  await page.goto('/jobs/new');
  await page
    .locator('.tf-code-editor .cm-content')
    .fill(`mkdir -p out && cat inputs/${name} > out/result`);
  const picker = page.locator('.tf-resource-picker__field');
  await picker.fill(name);
  await page.locator('.tf-resource-picker__option', { hasText: name }).click();
  await expect(page.locator('.tf-job-resources-fields__row--input')).toHaveCount(1);
  await page.locator('.tf-job-resources-fields__add-output').click();
  await page.locator('.tf-job-resources-fields__output-name').fill('result');
  await page
    .locator('.tf-job-resources-fields__row--output .tf-job-resources-fields__path')
    .fill('out/result');
  await page.locator('.tf-new-job button[type="submit"]').click();
  await page.waitForURL(/\/jobs\/[0-9a-f-]{36}$/);

  await expectStatus(cardStatus(page), 'succeeded', 60_000);
  const download = page.locator(
    'tf-job-card-resources .tf-job-resources__item--ready a.tf-job-resources__download',
  );
  await expect(download).toBeVisible({ timeout: 30_000 });
  const href = await download.getAttribute('href');
  const response = await page.request.get(href ?? '');
  expect(response.ok()).toBe(true);
  expect(
    untar(await response.body())
      .get('result')
      ?.toString(),
  ).toBe(content);
});
