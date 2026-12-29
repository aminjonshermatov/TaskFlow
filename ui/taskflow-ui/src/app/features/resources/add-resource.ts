import type { ResourceFile } from '@entities/resource/data/prepare-protocol';
import {
  RESOURCE_MAX_FILES,
  RESOURCE_MAX_SIZE_BYTES,
  RESOURCE_NAME_MAX_LENGTH,
} from '@entities/resource/model/resource';
import { firstFileConflict } from '@entities/resource/model/resource-paths';

export interface PickedItem {
  readonly id: string;
  readonly name: string;
  readonly folder: boolean;
  readonly files: readonly ResourceFile[];
}

export type AddResourceProblem =
  | { readonly kind: 'empty' }
  | { readonly kind: 'conflict'; readonly path: string }
  | { readonly kind: 'tooLarge' }
  | { readonly kind: 'tooManyFiles' }
  | { readonly kind: 'name' };

let nextItemId = 0;

export function pickedFiles(files: readonly File[]): PickedItem[] {
  return files.map((file) => ({
    id: `item-${String(++nextItemId)}`,
    name: file.name,
    folder: false,
    files: [{ path: file.name, file }],
  }));
}

export function pickedFolder(files: readonly File[]): PickedItem | null {
  const first = files[0]?.webkitRelativePath ?? '';
  const name = first.slice(0, Math.max(0, first.indexOf('/')));
  if (name === '') {
    return null;
  }
  return {
    id: `item-${String(++nextItemId)}`,
    name,
    folder: true,
    files: files
      .map((file) => ({ path: file.webkitRelativePath, file }))
      .filter(({ path }) => path.startsWith(`${name}/`) && path.length > name.length + 1)
      .sort((a, b) => (a.path < b.path ? -1 : a.path > b.path ? 1 : 0)),
  };
}

export function resourceFilesOf(items: readonly PickedItem[]): ResourceFile[] {
  return items.flatMap((item) => item.files);
}

export function addResourceProblem(
  items: readonly PickedItem[],
  name: string,
): AddResourceProblem | null {
  const files = resourceFilesOf(items);
  if (files.length === 0) {
    return { kind: 'empty' };
  }
  const conflict = firstFileConflict(files.map(({ path }) => path));
  if (conflict !== null) {
    return { kind: 'conflict', path: conflict };
  }
  if (files.length > RESOURCE_MAX_FILES) {
    return { kind: 'tooManyFiles' };
  }
  if (files.reduce((total, { file }) => total + file.size, 0) > RESOURCE_MAX_SIZE_BYTES) {
    return { kind: 'tooLarge' };
  }
  const trimmed = name.trim();
  if (
    trimmed === '' ||
    trimmed.length > RESOURCE_NAME_MAX_LENGTH ||
    /[/\\]/.test(trimmed) ||
    trimmed === '.' ||
    trimmed === '..'
  ) {
    return { kind: 'name' };
  }
  return null;
}
