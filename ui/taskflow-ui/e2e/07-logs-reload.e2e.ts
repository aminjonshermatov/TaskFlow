import { expect, test } from '@playwright/test';
import { cardStatus, createJob, expectStatus, logLines } from './ui';

const LINES = 600;
const ROW_HEIGHT_PX = 20;

test('a finished job shows every log line once after a reload, history included', async ({
  page,
}) => {
  await createJob(page, { command: `for i in $(seq 1 ${String(LINES)}); do echo line $i; done` });
  await expectStatus(cardStatus(page), 'succeeded', 30_000);

  await page.reload();
  const viewport = page.locator('.tf-log-terminal__viewport');
  await expect(logLines(page).first()).toBeVisible();

  await expect
    .poll(
      async () => {
        await viewport.evaluate((element) => {
          element.scrollTop = 0;
        });
        return logLines(page).first().textContent();
      },
      { timeout: 30_000 },
    )
    .toBe('line 1');

  const seen = new Set<string>();
  for (;;) {
    for (const text of await logLines(page).allTextContents()) {
      seen.add(text);
    }
    const atEnd = await viewport.evaluate((element) => {
      const before = element.scrollTop;
      element.scrollTop = before + element.clientHeight;
      return element.scrollTop === before;
    });
    if (atEnd) {
      break;
    }
    await expect(logLines(page).first()).toBeVisible();
  }

  const expected = Array.from({ length: LINES }, (_, index) => `line ${String(index + 1)}`);
  expect([...seen].sort()).toEqual([...expected].sort());
  const rows = await page
    .locator('.tf-log-terminal__spacer-y')
    .evaluate((element) => element.getBoundingClientRect().height);
  expect(rows / ROW_HEIGHT_PX).toBe(LINES + 1);
});
