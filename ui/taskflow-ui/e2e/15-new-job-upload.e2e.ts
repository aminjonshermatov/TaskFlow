import { randomBytes } from 'node:crypto';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test } from '@playwright/test';
import { cardStatus, expectStatus, logLines } from './ui';

let dir: string;

test.beforeAll(() => {
  dir = mkdtempSync(join(tmpdir(), 'taskflow-e2e-new-job-upload-'));
});

test.afterAll(() => {
  rmSync(dir, { recursive: true, force: true });
});

test('a file uploaded from the new job form becomes its input and the job reads it', async ({
  page,
}) => {
  const name = `upload-${String(Date.now())}.txt`;
  const content = randomBytes(16).toString('hex');
  const path = join(dir, name);
  writeFileSync(path, content);

  await page.goto('/jobs/new');
  await page.locator('.tf-code-editor .cm-content').fill(`cat inputs/${name}`);
  await page.locator('.tf-job-resources-fields__upload').click();
  const dialog = page.locator('tf-add-resource-dialog');
  await dialog.locator('.tf-add-resource__picker').first().setInputFiles(path);
  await dialog.locator('.tf-add-resource__submit').click();
  await expect(dialog).toBeHidden();

  await expect(page.locator('.tf-job-resources-fields__row--input')).toHaveCount(1);
  await expect(page.locator('.tf-job-resources-fields__progress')).toHaveCount(0, {
    timeout: 30_000,
  });
  await page.locator('.tf-new-job button[type="submit"]').click();
  await page.waitForURL(/\/jobs\/[0-9a-f-]{36}$/);

  await expectStatus(cardStatus(page), 'succeeded', 60_000);
  await expect(logLines(page).first()).toHaveText(content);
});
