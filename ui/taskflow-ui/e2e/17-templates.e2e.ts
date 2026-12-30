import { type Page, expect, test } from '@playwright/test';
import { API_URL } from './stack';

async function setCommand(page: Page, command: string): Promise<void> {
  await page.locator('.tf-editor__panel .tf-code-editor .cm-content').fill(command);
}

test('a run built with the mouse is saved as a template and runs with a parameter', async ({
  page,
  request,
}) => {
  test.setTimeout(120_000);
  const name = `e2e-template-${String(Date.now())}`;

  await page.goto('/templates/new');
  await page.locator('.tf-editor__name').fill(name);

  const node = (key: string) => page.locator(`.tf-editor-canvas__node[aria-label="${key}"]`);
  await node('task-1').click();
  await expect(page.locator('.tf-editor__key')).toHaveValue('task-1');
  await page.locator('.tf-editor__key').fill('build');
  await setCommand(page, 'echo built');

  await page.locator('.tf-editor__add').click();
  await expect(page.locator('.tf-editor__key')).toHaveValue('task-2');
  await page.locator('.tf-editor__key').fill('ship');
  await setCommand(page, 'echo "env=[$TASKFLOW_PARAM_env]"');

  const port = node('build').locator('.tf-editor-canvas__port');
  const portBox = await port.boundingBox();
  const shipBox = await node('ship').boundingBox();
  if (portBox === null || shipBox === null) {
    throw new Error('nodes are not on the canvas');
  }
  await page.mouse.move(portBox.x + portBox.width / 2, portBox.y + portBox.height / 2);
  await page.mouse.down();
  await page.mouse.move(shipBox.x + shipBox.width / 2, shipBox.y + shipBox.height / 2, {
    steps: 8,
  });
  await page.mouse.up();
  await expect(page.locator('.tf-editor-canvas__edge')).toHaveCount(1);
  await page.locator('.tf-editor__arrange').click();

  await page.locator('.tf-editor-canvas__svg').click({ position: { x: 5, y: 5 } });
  await page.locator('.tf-editor__add-param').click();
  await page.locator('.tf-editor__param-name').fill('env');
  await page.locator('.tf-editor__param input[type="checkbox"]').check();
  await page.locator('.tf-editor__save').click();

  await expect(page).toHaveURL(/\/templates\/[0-9a-f-]{36}$/);
  const templateId = page.url().split('/').at(-1) ?? '';
  try {
    await expect(page.locator('tf-run-graph .tf-run-graph__node')).toHaveCount(2);
    await page.locator('.tf-template__run').click();
    await page.locator('input[data-param="env"]').fill('prod; echo pwned');
    await page.locator('.tf-run-template__submit').click();

    await expect(page).toHaveURL(/\/runs\/[0-9a-f-]{36}$/);
    await expect(page.locator('.tf-run-details__template')).toBeVisible();
    await expect(page.locator('.tf-run-details__header tf-job-status-chip')).toHaveAttribute(
      'title',
      'succeeded',
      { timeout: 60_000 },
    );

    const runId = page.url().split('/').at(-1) ?? '';
    const run = (await (await request.get(`${API_URL}/api/runs/${runId}`)).json()) as {
      tasks: { key: string; jobId: string }[];
    };
    const ship = run.tasks.find((task) => task.key === 'ship');
    await expect
      .poll(async () => {
        const logs = (await (
          await request.get(`${API_URL}/api/jobs/${ship?.jobId ?? ''}/logs`)
        ).json()) as {
          lines: { text: string }[];
        };
        return logs.lines.map((line) => line.text);
      })
      .toEqual(['env=[prod; echo pwned]']);
  } finally {
    await request.delete(`${API_URL}/api/templates/${templateId}`);
  }
});
