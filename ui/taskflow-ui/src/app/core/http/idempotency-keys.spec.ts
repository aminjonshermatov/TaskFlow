import { IdempotencyKeys } from '@core/http/idempotency-keys';

describe('IdempotencyKeys', () => {
  let issued: number;
  let keys: IdempotencyKeys;

  beforeEach(() => {
    issued = 0;
    keys = new IdempotencyKeys(() => `key-${String(++issued)}`);
  });

  it('creates a key on the first send and reuses it for the same body', () => {
    expect(keys.keyFor({ command: 'a' })).toBe('key-1');
    expect(keys.keyFor({ command: 'a' })).toBe('key-1');
  });

  it('issues a new key once the body changes', () => {
    keys.keyFor({ command: 'a' });

    expect(keys.keyFor({ command: 'b' })).toBe('key-2');
  });

  it('issues a new key after it is forgotten, even for the same body', () => {
    keys.keyFor({ command: 'a' });
    keys.forget();

    expect(keys.keyFor({ command: 'a' })).toBe('key-2');
  });

  it('uses random UUIDs by default', () => {
    expect(new IdempotencyKeys().keyFor({})).toMatch(/^[0-9a-f-]{36}$/);
  });
});
