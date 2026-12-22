import { randomUuid } from '@core/browser/random-uuid';

export class IdempotencyKeys {
  private current: { readonly key: string; readonly body: string } | null = null;

  constructor(private readonly newKey: () => string = randomUuid) {}

  keyFor(body: unknown): string {
    const fingerprint = JSON.stringify(body);
    if (this.current?.body !== fingerprint) {
      this.current = { key: this.newKey(), body: fingerprint };
    }
    return this.current.key;
  }

  forget(): void {
    this.current = null;
  }
}
