import { type Locator, expect, test } from '@playwright/test';
import { cardStatus, confirmCancel, createJob, expectStatus } from './ui';

async function boxOf(locator: Locator) {
  const box = await locator.boundingBox();
  if (box === null) {
    throw new Error('The window is not visible');
  }
  return box;
}

test('a terminal window runs commands next to the job, moves, resizes and survives navigation', async ({
  page,
}) => {
  await createJob(page, { command: 'echo from-the-job > note.txt; exec sleep 100' });
  await expectStatus(cardStatus(page), 'running', 30_000);

  await page.locator('.tf-job-card__terminal').click();
  const frame = page.locator('tf-terminal-window');
  const terminal = frame.locator('tf-attempt-terminal');
  const screen = terminal.locator('.xterm-rows');
  await expect(terminal).toHaveClass(/tf-attempt-terminal--open/);
  await page.keyboard.type('cat note.txt; echo typed-$((40 + 2)); stty size\n');
  await expect(screen).toContainText('from-the-job');
  await expect(screen).toContainText('typed-42');
  await expect(page.locator('.tf-job-attempt-row__terminal')).toBeVisible();

  const before = await boxOf(frame);
  await page.mouse.move(before.x + 200, before.y + 20);
  await page.mouse.down();
  await page.mouse.move(before.x + 100, before.y - 30, { steps: 5 });
  await page.mouse.up();
  const moved = await boxOf(frame);
  expect([moved.x, moved.y]).toEqual([before.x - 100, before.y - 50]);

  await page.mouse.move(moved.x + 8, moved.y + 8);
  await page.mouse.down();
  await page.mouse.move(moved.x - 92, moved.y - 42, { steps: 5 });
  await page.mouse.up();
  const resized = await boxOf(frame);
  expect([resized.width, resized.height]).toEqual([moved.width + 100, moved.height + 50]);
  await page.keyboard.type('clear; echo rows-$(tput lines)\n');
  const rows = await screen.locator('> div').count();
  await expect(screen).toContainText(`rows-${String(rows)}`);

  await page.locator('mat-nav-list a[href$="/workers"]').click();
  await expect(page).toHaveURL(/\/workers$/);
  await frame.locator('.tf-terminal-window__minimize').click();
  await expect(terminal).toBeHidden();
  await frame.locator('.tf-terminal-window__restore').click();
  await expect(screen).toHaveClass(/xterm-focus/);
  await page.keyboard.type('echo still-$((1 + 1))-here\n');
  await expect(screen).toContainText('still-2-here');
  await expect(screen).toContainText(`rows-${String(rows)}`);

  await page.keyboard.type('exit\n');
  await expect(terminal).toHaveClass(/tf-attempt-terminal--closed/);
  await terminal.locator('.tf-attempt-terminal__reopen').click();
  await expect(terminal).toHaveClass(/tf-attempt-terminal--open/);

  await page.goBack();
  await confirmCancel(page);
  await expectStatus(cardStatus(page), 'canceled');
  await expect(terminal).toHaveClass(/tf-attempt-terminal--closed/);
  await expect(terminal.locator('.tf-attempt-terminal__reopen')).toHaveCount(0);
  await frame.locator('.tf-terminal-window__close').click();
  await expect(frame).toHaveCount(0);
});
