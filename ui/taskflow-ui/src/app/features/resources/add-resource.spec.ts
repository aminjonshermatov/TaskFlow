import {
  type DroppedDirectoryEntry,
  type DroppedEntry,
  type DroppedFileEntry,
  addResourceProblem,
  droppedItems,
  pickedFiles,
} from './add-resource';

function fileEntry(fullPath: string, content = 'x'): DroppedFileEntry {
  const name = fullPath.slice(fullPath.lastIndexOf('/') + 1);
  const file = new File([content], name);
  return {
    name,
    fullPath,
    isFile: true,
    isDirectory: false,
    file: (success) => {
      success(file);
    },
  };
}

function directoryEntry(
  fullPath: string,
  children: DroppedEntry[],
  batch = 2,
): DroppedDirectoryEntry {
  const name = fullPath.slice(fullPath.lastIndexOf('/') + 1);
  return {
    name,
    fullPath,
    isFile: false,
    isDirectory: true,
    createReader: () => {
      let offset = 0;
      return {
        readEntries: (success) => {
          const next = children.slice(offset, offset + batch);
          offset += batch;
          success(next);
        },
      };
    },
  };
}

describe('dropped files and folders', () => {
  it('keeps dropped files at the root and folders under their names, reading every batch', async () => {
    const items = await droppedItems([
      fileEntry('/readme.md'),
      directoryEntry('/site', [
        fileEntry('/site/index.html'),
        directoryEntry('/site/assets', [
          fileEntry('/site/assets/a.js'),
          fileEntry('/site/assets/b.js'),
        ]),
        fileEntry('/site/zz.txt'),
      ]),
      directoryEntry('/docs', [fileEntry('/docs/guide.md')]),
      directoryEntry('/empty', []),
    ]);

    expect(items.map(({ name, folder }) => ({ name, folder }))).toEqual([
      { name: 'readme.md', folder: false },
      { name: 'site', folder: true },
      { name: 'docs', folder: true },
    ]);
    expect(items.flatMap((item) => item.files.map(({ path }) => path))).toEqual([
      'readme.md',
      'site/assets/a.js',
      'site/assets/b.js',
      'site/index.html',
      'site/zz.txt',
      'docs/guide.md',
    ]);
  });

  it('reports a file picked twice and an empty pick', () => {
    expect(addResourceProblem([], 'x')).toEqual({ kind: 'empty' });
    expect(
      addResourceProblem(
        [...pickedFiles([new File(['a'], 'a.txt')]), ...pickedFiles([new File(['b'], 'a.txt')])],
        'x',
      ),
    ).toEqual({ kind: 'conflict', path: 'a.txt' });
  });
});
