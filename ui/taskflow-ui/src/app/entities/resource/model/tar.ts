export interface TarSource {
  readonly path: string;
  readonly data: Blob;
  readonly mtimeMs: number;
}

const BLOCK = 512;
const NAME_LENGTH = 100;
const PREFIX_LENGTH = 155;
const FILE_MODE = 0o644;
const encoder = new TextEncoder();

export function tarParts(sources: readonly TarSource[]): BlobPart[] {
  const parts: BlobPart[] = [];
  for (const source of sources) {
    const mtime = Math.max(0, Math.floor(source.mtimeMs / 1000));
    const names = splitName(source.path);
    if (names === null) {
      const record = paxRecord('path', source.path);
      parts.push(header({ name: 'PaxHeader', size: record.length, mtime, type: 'x' }), record);
      parts.push(padding(record.length));
      parts.push(header({ name: truncate(source.path), size: source.data.size, mtime, type: '0' }));
    } else {
      parts.push(header({ ...names, size: source.data.size, mtime, type: '0' }));
    }
    parts.push(source.data, padding(source.data.size));
  }
  parts.push(new Uint8Array(BLOCK * 2));
  return parts;
}

function splitName(path: string): { name: string; prefix?: string } | null {
  if (byteLength(path) <= NAME_LENGTH) {
    return { name: path };
  }
  for (let slash = path.indexOf('/'); slash !== -1; slash = path.indexOf('/', slash + 1)) {
    const prefix = path.slice(0, slash);
    const name = path.slice(slash + 1);
    if (byteLength(prefix) <= PREFIX_LENGTH && byteLength(name) <= NAME_LENGTH && name !== '') {
      return { name, prefix };
    }
  }
  return null;
}

function paxRecord(key: string, value: string): Uint8Array<ArrayBuffer> {
  const body = ` ${key}=${value}\n`;
  const base = byteLength(body);
  let length = base + String(base).length;
  if (String(length).length > String(base).length) {
    length = base + String(length).length;
  }
  return encoder.encode(`${String(length)}${body}`);
}

function header(entry: {
  readonly name: string;
  readonly prefix?: string;
  readonly size: number;
  readonly mtime: number;
  readonly type: string;
}): Uint8Array<ArrayBuffer> {
  const block = new Uint8Array(BLOCK);
  write(block, 0, NAME_LENGTH, entry.name);
  writeOctal(block, 100, 8, FILE_MODE);
  writeOctal(block, 108, 8, 0);
  writeOctal(block, 116, 8, 0);
  writeOctal(block, 124, 12, entry.size);
  writeOctal(block, 136, 12, entry.mtime);
  block.fill(0x20, 148, 156);
  write(block, 156, 1, entry.type);
  write(block, 257, 6, 'ustar\0');
  write(block, 263, 2, '00');
  write(block, 345, PREFIX_LENGTH, entry.prefix ?? '');
  const checksum = block.reduce((sum, byte) => sum + byte, 0);
  write(block, 148, 8, `${checksum.toString(8).padStart(6, '0')}\0 `);
  return block;
}

function write(block: Uint8Array, offset: number, length: number, value: string): void {
  block.set(encoder.encode(value).subarray(0, length), offset);
}

function writeOctal(block: Uint8Array, offset: number, length: number, value: number): void {
  write(block, offset, length, `${value.toString(8).padStart(length - 1, '0')}\0`);
}

function padding(size: number): Uint8Array<ArrayBuffer> {
  return new Uint8Array((BLOCK - (size % BLOCK)) % BLOCK);
}

function truncate(path: string): string {
  let name = path;
  while (byteLength(name) > NAME_LENGTH) {
    name = name.slice(1);
  }
  return name;
}

function byteLength(value: string): number {
  return encoder.encode(value).byteLength;
}
