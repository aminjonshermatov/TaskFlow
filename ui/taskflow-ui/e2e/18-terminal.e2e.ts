import { expect, test } from '@playwright/test';
import { API_URL } from './stack';
import { cardStatus, confirmCancel, createJob, expectStatus } from './ui';

test('a terminal opens next to a running command, runs commands and closes with the attempt', async ({
  page,
  request,
}) => {
  const id = await createJob(page, { command: 'echo from-the-job > note.txt; exec sleep 100' });
  await expectStatus(cardStatus(page), 'running', 30_000);
  const job = (await (await request.get(`${API_URL}/api/jobs/${id}`)).json()) as {
    terminalEnabled?: boolean;
  };
  test.skip(job.terminalEnabled !== true, 'start the stack with TASKFLOW_TERMINAL=true');

  await page.locator('.tf-job-card__terminal').click();
  const terminal = page.locator('tf-attempt-terminal');
  const screen = terminal.locator('.xterm-rows');
  await expect(terminal).toHaveClass(/tf-attempt-terminal--open/);
  await page.keyboard.type("cat note.txt; echo typed-$((40 + 2)); ps ax | grep -c 'sleep 10[0]'\n");
  await expect(screen).toContainText('from-the-job');
  await expect(screen).toContainText('typed-42');
  await expect(page.locator('.tf-job-attempt-row__terminal')).toBeVisible();

  await page.keyboard.type('exit\n');
  await expect(terminal).toHaveClass(/tf-attempt-terminal--closed/);
  await expect(screen).toContainText('typed-42');
  await terminal.locator('.tf-attempt-terminal__reopen').click();
  await expect(terminal).toHaveClass(/tf-attempt-terminal--open/);

  await confirmCancel(page);
  await expectStatus(cardStatus(page), 'canceled');
  await expect(terminal).toHaveClass(/tf-attempt-terminal--closed/);
  await expect(terminal.locator('.tf-attempt-terminal__reopen')).toHaveCount(0);
  await terminal.locator('.tf-attempt-terminal__dismiss').click();
  await expect(terminal).toHaveCount(0);
});
