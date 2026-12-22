import { expect, test } from '@playwright/test';
import {
  cardStatus,
  collectLog,
  createJob,
  expectStatus,
  logLines,
  numberedLines,
  scrollLogToTop,
} from './ui';

const LINES = 600;

test('a finished job shows every log line once after a reload, history included', async ({
  page,
}) => {
  await createJob(page, { command: `for i in $(seq 1 ${String(LINES)}); do echo line $i; done` });
  await expectStatus(cardStatus(page), 'succeeded', 30_000);

  await page.reload();
  await expect(logLines(page).first()).toBeVisible();
  await scrollLogToTop(page, 'line 1');
  const log = await collectLog(page);

  expect([...log.lines].sort()).toEqual(numberedLines('line', LINES).sort());
  expect(log.rows).toBe(LINES + 1);
});
