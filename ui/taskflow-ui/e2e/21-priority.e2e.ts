import { expect, test } from '@playwright/test';
import { API_URL } from './stack';
import { cardStatus, createJob, expectStatus, jobRow } from './ui';

test('a high priority job is marked in the card and in the list, and a copy keeps it', async ({
  page,
}) => {
  const id = await createJob(page, { command: 'echo urgent', priority: 'high' });
  await expect(page.locator('.tf-job-card-fields__priority .tf-job-priority--high')).toBeVisible();
  await expectStatus(cardStatus(page), 'succeeded', 30_000);

  await page.goto('/jobs');
  await expect(jobRow(page, id).locator('.tf-job-priority--high')).toBeVisible();

  await page.goto(`/jobs/new?from=${id}`);
  await expect(page.locator('.tf-spec tf-job-priority-select select')).toHaveValue('high');
});

test('a template sets the priority of its run and a task keeps its own', async ({
  page,
  request,
}) => {
  await page.goto('/templates/new');
  await page.locator('.tf-editor__name').fill(`e2e-priority-${String(Date.now())}`);
  await page.locator('.tf-editor__priority select').selectOption('low');
  const task = page.locator('.tf-editor__panel tf-job-priority-select select');
  await page.locator('.tf-editor-canvas__node[aria-label="task-1"]').click();
  await expect(task).toHaveValue('');
  await page.locator('.tf-editor__add').click();
  await expect(page.locator('.tf-editor__key')).toHaveValue('task-2');
  await task.selectOption('high');
  await page.locator('.tf-editor__save').click();
  await expect(page).toHaveURL(/\/templates\/[0-9a-f-]{36}$/);
  const templateId = page.url().split('/').at(-1) ?? '';
  try {
    await page.locator('.tf-template__run').click();
    await page.locator('.tf-run-template__submit').click();
    await expect(page).toHaveURL(/\/runs\/[0-9a-f-]{36}$/);
    await expect(page.locator('.tf-run-details__header .tf-job-priority--low')).toBeVisible();

    const runId = page.url().split('/').at(-1) ?? '';
    const run = (await (await request.get(`${API_URL}/api/runs/${runId}`)).json()) as {
      tasks: { key: string; jobId: string }[];
    };
    const priorities: Record<string, string> = {};
    for (const { key, jobId } of run.tasks) {
      const job = (await (await request.get(`${API_URL}/api/jobs/${jobId}`)).json()) as {
        priority: string;
      };
      priorities[key] = job.priority;
    }
    expect(priorities).toEqual({ 'task-1': 'low', 'task-2': 'high' });
  } finally {
    await request.delete(`${API_URL}/api/templates/${templateId}`);
  }
});
