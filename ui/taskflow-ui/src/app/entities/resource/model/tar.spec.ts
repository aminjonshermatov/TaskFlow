import { type TarSource, tarParts } from './tar';

interface Entry {
  readonly name: string;
  readonly prefix: string;
  readonly type: string;
  readonly size: number;
  readonly checksumOk: boolean;
  readonly content: string;
}

const decoder = new TextDecoder();

function text(bytes: Uint8Array, offset: number, length: number): string {
  const slice = bytes.subarray(offset, offset + length);
  const end = slice.indexOf(0);
  return decoder.decode(end === -1 ? slice : slice.subarray(0, end));
}

async function read(
  sources: readonly TarSource[],
): Promise<{ entries: Entry[]; bytes: Uint8Array }> {
  const bytes = new Uint8Array(await new Blob(tarParts(sources)).arrayBuffer());
  const entries: Entry[] = [];
  let offset = 0;
  while (bytes.subarray(offset, offset + 512).some((byte) => byte !== 0)) {
    const block = bytes.subarray(offset, offset + 512);
    const size = parseInt(text(block, 124, 12), 8);
    const stored = parseInt(text(block, 148, 8), 8);
    const sum = block.reduce(
      (total, byte, index) => total + (index >= 148 && index < 156 ? 0x20 : byte),
      0,
    );
    entries.push({
      name: text(block, 0, 100),
      prefix: text(block, 345, 155),
      type: text(block, 156, 1),
      size,
      checksumOk: stored === sum,
      content: decoder.decode(bytes.subarray(offset + 512, offset + 512 + size)),
    });
    offset += 512 + Math.ceil(size / 512) * 512;
  }
  return { entries, bytes: bytes.subarray(offset) };
}

const source = (path: string, content: string): TarSource => ({
  path,
  data: new Blob([content]),
  mtimeMs: 1_700_000_000_000,
});

describe('tarParts', () => {
  it('writes a ustar header and padded content per file and ends with two zero blocks', async () => {
    const { entries, bytes } = await read([
      source('a.txt', 'alpha'),
      source('nested/b.txt', 'beta!'),
    ]);

    expect(
      entries.map(({ name, type, size, checksumOk, content }) => ({
        name,
        type,
        size,
        checksumOk,
        content,
      })),
    ).toEqual([
      { name: 'a.txt', type: '0', size: 5, checksumOk: true, content: 'alpha' },
      { name: 'nested/b.txt', type: '0', size: 5, checksumOk: true, content: 'beta!' },
    ]);
    expect(bytes.byteLength).toBe(1024);
  });

  it('splits a long path into prefix and name', async () => {
    const path = `${'d'.repeat(120)}/file.txt`;

    const { entries } = await read([source(path, 'x')]);

    expect(entries.map(({ prefix, name }) => ({ prefix, name }))).toEqual([
      { prefix: 'd'.repeat(120), name: 'file.txt' },
    ]);
  });

  it('puts a path that does not fit into a PAX record before the file', async () => {
    const path = `dir/${'f'.repeat(150)}.txt`;

    const { entries } = await read([source(path, 'x')]);

    expect(entries.map(({ type }) => type)).toEqual(['x', '0']);
    const record = entries[0]?.content ?? '';
    expect(record).toBe(`${String(record.length)} path=${path}\n`);
    expect(entries[1]?.content).toBe('x');
  });
});
