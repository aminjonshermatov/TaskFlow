import { expect, test } from '@playwright/test';
import { cardStatus, createJob, expectStatus } from './ui';

test('a failed job keeps its sandbox: files are readable in the terminal until it is deleted', async ({
  page,
}) => {
  await createJob(page, {
    command: 'echo from-workdir > note.txt; echo from-tmp > /tmp/dump; exit 3',
    holdMinutes: 5,
  });
  await expectStatus(cardStatus(page), 'failed', 30_000);
  await expect(page.locator('.tf-job-card__held')).toBeVisible();

  await page.locator('.tf-job-card__terminal').click();
  const terminal = page.locator('tf-terminal-window tf-attempt-terminal');
  await expect(terminal).toHaveClass(/tf-attempt-terminal--open/);
  await page.keyboard.type('cat note.txt /tmp/dump\n');
  await expect(terminal.locator('.xterm-rows')).toContainText('from-workdir');
  await expect(terminal.locator('.xterm-rows')).toContainText('from-tmp');

  await page.locator('.tf-job-card__release').click();
  await expect(terminal).toHaveClass(/tf-attempt-terminal--closed/);
  await expect(page.locator('.tf-job-card__held')).toHaveCount(0);
  await expect(page.locator('.tf-job-card__terminal')).toHaveCount(0);
  await expect(terminal.locator('.tf-attempt-terminal__reopen')).toHaveCount(0);
});
