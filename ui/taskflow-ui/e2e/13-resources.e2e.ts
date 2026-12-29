import { createHash, randomBytes } from 'node:crypto';
import { mkdtempSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { type Page, expect, test } from '@playwright/test';

const SIZE_100_MIB = 100 * 1024 * 1024;
const LONG_TASK_BUDGET_MS = 200;

let dir: string;

test.beforeAll(() => {
  dir = mkdtempSync(join(tmpdir(), 'taskflow-e2e-resources-'));
});

test.afterAll(() => {
  rmSync(dir, { recursive: true, force: true });
});

async function watchLongTasks(page: Page): Promise<void> {
  await page.addInitScript(() => {
    const durations: number[] = [];
    Object.assign(window, { tfLongTasks: durations });
    new PerformanceObserver((list) => {
      for (const entry of list.getEntries()) {
        durations.push(entry.duration);
      }
    }).observe({ type: 'longtask', buffered: true });
  });
}

async function longestTask(page: Page): Promise<number> {
  return page.evaluate(() =>
    Math.max(0, ...(window as unknown as { tfLongTasks: number[] }).tfLongTasks),
  );
}

function row(page: Page, name: string) {
  return page.locator('.tf-resources__row', { hasText: name });
}

async function download(page: Page, name: string): Promise<Buffer> {
  const href = await row(page, name).locator('a.tf-resources__download').getAttribute('href');
  expect(href).not.toBeNull();
  const response = await page.request.get(href ?? '');
  expect(response.ok()).toBe(true);
  return response.body();
}

test('a 100 MiB file uploads from the browser with progress and downloads with the same bytes', async ({
  page,
}) => {
  const name = `big-${String(Date.now())}.bin`;
  const content = randomBytes(SIZE_100_MIB);
  const path = join(dir, name);
  writeFileSync(path, content);
  await watchLongTasks(page);

  await page.goto('/resources');
  await page.locator('.tf-resources__picker').first().setInputFiles(path);

  const upload = page.locator('.tf-resources__uploading', { hasText: name });
  await expect(upload).toBeVisible();
  await expect(upload.locator('mat-progress-bar')).toBeVisible();
  await expect(upload).toBeHidden({ timeout: 90_000 });
  await expect(row(page, name).locator('.tf-resources__status--ready')).toBeVisible();

  expect(await longestTask(page)).toBeLessThan(LONG_TASK_BUDGET_MS);
  const downloaded = await download(page, name);
  expect(createHash('sha256').update(downloaded).digest('hex')).toBe(
    createHash('sha256').update(content).digest('hex'),
  );
});

test('a directory uploads as a tar of its content', async ({ page }) => {
  const name = `site-${String(Date.now())}`;
  const root = join(dir, name);
  mkdirSync(join(root, 'assets'), { recursive: true });
  writeFileSync(join(root, 'index.html'), '<h1>hi</h1>');
  writeFileSync(join(root, 'assets', 'app.js'), 'console.log(1);');

  await page.goto('/resources');
  await page.locator('.tf-resources__picker').nth(1).setInputFiles(root);

  await expect(row(page, name).locator('.tf-resources__status--ready')).toBeVisible({
    timeout: 30_000,
  });
  const tar = (await download(page, name)).toString('latin1');
  expect(tar).toContain('assets/app.js');
  expect(tar).toContain('index.html');
  expect(tar).toContain('console.log(1);');
});
