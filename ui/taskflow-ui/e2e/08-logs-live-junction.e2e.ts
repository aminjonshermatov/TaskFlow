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

const LINES = 400;

test('a card opened mid-output joins history and live lines without gaps or repeats', async ({
  page,
}) => {
  await createJob(page, {
    command: `for i in $(seq 1 ${String(LINES)}); do echo tick $i; sleep 0.02; done`,
  });
  await expectStatus(cardStatus(page), 'running', 30_000);
  await expect(logLines(page).first()).toBeVisible();

  await page.reload();
  await expectStatus(cardStatus(page), 'succeeded', 60_000);
  await scrollLogToTop(page, 'tick 1');
  const log = await collectLog(page);

  expect([...log.lines].sort()).toEqual(numberedLines('tick', LINES).sort());
  expect(log.rows).toBe(LINES + 1);
});
