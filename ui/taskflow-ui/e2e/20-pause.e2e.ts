import { expect, test } from '@playwright/test';
import { cardStatus, createJob, expectStatus } from './ui';

test('a paused command stands still, can be looked at in the terminal and goes on', async ({
  page,
}) => {
  await createJob(page, {
    command: 'until [ -e stop ]; do sleep 0.1; done; echo went-on > note.txt; exec sleep 3',
  });
  await expectStatus(cardStatus(page), 'running', 30_000);

  await page.locator('.tf-job-card__pause').click();
  await expect(page.locator('.tf-job-card__held--paused')).toBeVisible();
  await expect(page.locator('.tf-job-card__pause')).toHaveCount(0);
  await expectStatus(cardStatus(page), 'running');

  await page.locator('.tf-job-card__terminal').click();
  const terminal = page.locator('tf-terminal-window tf-attempt-terminal');
  await expect(terminal).toHaveClass(/tf-attempt-terminal--open/);
  await page.keyboard.type('touch stop; sleep 1; ls note.txt || echo still-$((40 + 2))\n');
  await expect(terminal.locator('.xterm-rows')).toContainText('still-42');

  await page.locator('.tf-job-card__resume').click();
  await expect(page.locator('.tf-job-card__held--paused')).toHaveCount(0);
  await expectStatus(cardStatus(page), 'succeeded', 15_000);
  await expect(page.locator('.tf-job-card__pause')).toHaveCount(0);
});
