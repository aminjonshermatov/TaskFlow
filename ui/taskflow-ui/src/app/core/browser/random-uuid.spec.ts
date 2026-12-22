import { randomUuid } from './random-uuid';

const UUID_V4 = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;

describe('randomUuid', () => {
  it('uses crypto.randomUUID when the page is a secure context', () => {
    const source = {
      randomUUID: () => 'from-browser',
      getRandomValues: (array: Uint8Array<ArrayBuffer>) => crypto.getRandomValues(array),
    };

    expect(randomUuid(source)).toBe('from-browser');
  });

  it('builds a v4 UUID from random bytes over plain http, where randomUUID is missing', () => {
    const source = {
      getRandomValues: (array: Uint8Array<ArrayBuffer>) => array.fill(0xff),
    };

    const uuid = randomUuid(source);

    expect(uuid).toMatch(UUID_V4);
    expect(uuid).toBe('ffffffff-ffff-4fff-bfff-ffffffffffff');
  });

  it('gives different values on each call', () => {
    const source = {
      getRandomValues: (array: Uint8Array<ArrayBuffer>) => crypto.getRandomValues(array),
    };

    expect(randomUuid(source)).not.toBe(randomUuid(source));
  });
});
