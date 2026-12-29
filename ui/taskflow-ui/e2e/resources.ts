import { type Page, expect } from '@playwright/test';

export async function addResource(
  page: Page,
  paths: { files?: string[]; folder?: string },
  name?: string,
): Promise<void> {
  await page.goto('/resources');
  await page.locator('.tf-resources__add').click();
  const dialog = page.locator('tf-add-resource-dialog');
  const pickers = dialog.locator('.tf-add-resource__picker');
  if (paths.files !== undefined) {
    await pickers.nth(0).setInputFiles(paths.files);
  }
  if (paths.folder !== undefined) {
    await pickers.nth(1).setInputFiles(paths.folder);
  }
  if (name !== undefined) {
    await dialog.locator('.tf-add-resource__field input[type="text"]').fill(name);
  }
  await dialog.locator('.tf-add-resource__submit').click();
  await expect(dialog).toBeHidden();
}

export function untar(archive: Buffer): Map<string, Buffer> {
  const entries = new Map<string, Buffer>();
  let offset = 0;
  let longName: string | null = null;
  while (
    offset + 512 <= archive.length &&
    archive.subarray(offset, offset + 512).some((byte) => byte !== 0)
  ) {
    const header = archive.subarray(offset, offset + 512);
    const field = (start: number, length: number): string => {
      const raw = header.subarray(start, start + length);
      const end = raw.indexOf(0);
      return raw.subarray(0, end === -1 ? length : end).toString('utf8');
    };
    const size = parseInt(field(124, 12), 8);
    const type = field(156, 1);
    const prefix = field(345, 155);
    const body = archive.subarray(offset + 512, offset + 512 + size);
    if (type === 'x') {
      const match = /\d+ path=(.*)\n/.exec(body.toString('utf8'));
      longName = match?.[1] ?? null;
    } else if (type === '0' || type === '') {
      const name = longName ?? (prefix === '' ? field(0, 100) : `${prefix}/${field(0, 100)}`);
      entries.set(name, Buffer.from(body));
      longName = null;
    } else {
      longName = null;
    }
    offset += 512 + Math.ceil(size / 512) * 512;
  }
  return entries;
}
