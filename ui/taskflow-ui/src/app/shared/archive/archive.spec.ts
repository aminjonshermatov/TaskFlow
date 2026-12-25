import { byteStream, createTarGz, createZip, crc32, readAll, tarHeader } from './archive';

const encoder = new TextEncoder();
const decoder = new TextDecoder();

function decompress(data: Uint8Array, format: CompressionFormat): Promise<Uint8Array> {
  return readAll(byteStream(data).pipeThrough(new DecompressionStream(format)));
}

async function bytes(blob: Blob): Promise<Uint8Array> {
  return new Uint8Array(await blob.arrayBuffer());
}

describe('crc32', () => {
  it('matches the reference value', () => {
    expect(crc32(encoder.encode('123456789'))).toBe(0xcbf43926);
    expect(crc32(new Uint8Array())).toBe(0);
  });
});

describe('createZip', () => {
  it('stores each file deflated with its CRC, sizes and UTF-8 name', async () => {
    const files = [
      { name: 'attempt-1.log', data: encoder.encode('one\ntwo\n') },
      { name: 'attempt-2.log', data: encoder.encode('ünïcødé\n'.repeat(100)) },
    ];
    const zip = await bytes(await createZip(files, new Date(2026, 11, 25, 10, 26, 46)));
    const view = new DataView(zip.buffer);

    const end = zip.length - 22;
    expect(view.getUint32(end, true)).toBe(0x06054b50);
    expect(view.getUint16(end + 10, true)).toBe(2);
    let entry = view.getUint32(end + 16, true);

    for (const file of files) {
      expect(view.getUint32(entry, true)).toBe(0x02014b50);
      expect(view.getUint16(entry + 8, true) & 0x0800).toBe(0x0800);
      const crc = view.getUint32(entry + 16, true);
      const compressedSize = view.getUint32(entry + 20, true);
      const size = view.getUint32(entry + 24, true);
      const nameLength = view.getUint16(entry + 28, true);
      const local = view.getUint32(entry + 42, true);
      expect(decoder.decode(zip.subarray(entry + 46, entry + 46 + nameLength))).toBe(file.name);

      expect(view.getUint32(local, true)).toBe(0x04034b50);
      const dataAt = local + 30 + view.getUint16(local + 26, true);
      const content = await decompress(
        zip.subarray(dataAt, dataAt + compressedSize),
        'deflate-raw',
      );
      expect(Array.from(content)).toEqual(Array.from(file.data));
      expect(size).toBe(file.data.length);
      expect(crc).toBe(crc32(file.data));

      entry += 46 + nameLength;
    }
  });
});

describe('createTarGz', () => {
  it('writes ustar headers with a valid checksum, padded data and the end blocks', async () => {
    const data = encoder.encode('hello\n');
    const tar = await decompress(
      await bytes(await createTarGz([{ name: 'attempt-1.log', data }], new Date(0))),
      'gzip',
    );

    expect(tar.length).toBe(512 + 512 + 1024);
    const header = tar.subarray(0, 512);
    expect(decoder.decode(header.subarray(0, 13))).toBe('attempt-1.log');
    expect(decoder.decode(header.subarray(124, 135))).toBe(
      data.length.toString(8).padStart(11, '0'),
    );
    expect(decoder.decode(header.subarray(257, 262))).toBe('ustar');
    const stored = Number.parseInt(decoder.decode(header.subarray(148, 154)), 8);
    const sum = [...header].reduce((acc, byte, i) => acc + (i >= 148 && i < 156 ? 32 : byte), 0);
    expect(stored).toBe(sum);
    expect(Array.from(tar.subarray(512, 512 + data.length))).toEqual(Array.from(data));
    expect(tar.subarray(1024).every((byte) => byte === 0)).toBe(true);
  });

  it('puts the size in octal', () => {
    const header = tarHeader('a', 0o1234, new Date(0));
    expect(decoder.decode(header.subarray(124, 136))).toBe('00000001234\0');
  });
});
