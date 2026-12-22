import { TestBed } from '@angular/core/testing';
import type { SseStreamSpec } from '@core/api/sse-streams';
import { APP_CONFIG } from '@core/config/app-config';
import {
  EVENT_SOURCE,
  type EventSourceLike,
  SseClient,
  SseClosedError,
  type SseNotification,
  SseParseError,
  SSE_STALE_AFTER_MS,
  SseStaleError,
} from './sse-client';

interface TestMessages {
  readonly update: { readonly id: number };
  readonly end: { readonly status: string };
}

class FakeEventSource implements EventSourceLike {
  readyState = 0;
  closed = false;
  private readonly listeners = new Map<string, Set<(event: Event) => void>>();

  constructor(readonly url: string) {}

  addEventListener(type: string, listener: (event: Event) => void): void {
    const set = this.listeners.get(type) ?? new Set();
    set.add(listener);
    this.listeners.set(type, set);
  }

  removeEventListener(type: string, listener: (event: Event) => void): void {
    this.listeners.get(type)?.delete(listener);
  }

  close(): void {
    this.closed = true;
    this.readyState = 2;
  }

  emit(type: string, data?: string): void {
    const event = data === undefined ? new Event(type) : new MessageEvent(type, { data });
    for (const listener of this.listeners.get(type) ?? []) {
      listener(event);
    }
  }

  listenerCount(): number {
    return [...this.listeners.values()].reduce((sum, set) => sum + set.size, 0);
  }
}

describe('SseClient', () => {
  const stream: SseStreamSpec<TestMessages> = {
    path: '/api/test/stream',
    events: ['update', 'end'],
    completeOn: 'end',
  };
  let sources: FakeEventSource[];
  let client: SseClient;

  beforeEach(() => {
    sources = [];
    TestBed.configureTestingModule({
      providers: [
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: 'http://coordinator', httpRetryDelaysMs: [] },
        },
        {
          provide: EVENT_SOURCE,
          useValue: (url: string) => {
            const source = new FakeEventSource(url);
            sources.push(source);
            return source;
          },
        },
      ],
    });
    client = TestBed.inject(SseClient);
  });

  function connect() {
    const received: SseNotification<TestMessages>[] = [];
    const outcome: { completed: boolean; error?: unknown } = { completed: false };
    const subscription = client.connect(stream).subscribe({
      next: (notification) => received.push(notification),
      error: (error: unknown) => (outcome.error = error),
      complete: () => (outcome.completed = true),
    });
    const source = sources.at(-1);
    if (source === undefined) {
      throw new Error('No EventSource was created');
    }
    return { received, outcome, subscription, source };
  }

  it('opens one EventSource per subscription, on the API origin', () => {
    expect(sources).toHaveLength(0);

    const { source } = connect();

    expect(sources).toHaveLength(1);
    expect(source.url).toBe('http://coordinator/api/test/stream');
  });

  it('reports every open, including reconnects, and parses typed messages', () => {
    const { received, source } = connect();

    source.emit('open');
    source.emit('update', '{"id":1}');
    source.emit('error');
    source.emit('open');
    source.emit('ping', '{}');

    expect(received).toEqual([
      { type: 'open' },
      { type: 'message', event: 'update', data: { id: 1 } },
      { type: 'reconnecting' },
      { type: 'open' },
    ]);
  });

  it('completes and closes on the closing event', () => {
    const { received, outcome, source } = connect();

    source.emit('end', '{"status":"succeeded"}');

    expect(received.at(-1)).toEqual({
      type: 'message',
      event: 'end',
      data: { status: 'succeeded' },
    });
    expect(outcome.completed).toBe(true);
    expect(source.closed).toBe(true);
    expect(source.listenerCount()).toBe(0);
  });

  it('closes the EventSource when the subscriber leaves', () => {
    const { subscription, source } = connect();

    subscription.unsubscribe();

    expect(source.closed).toBe(true);
  });

  it('fails when the browser gives up reconnecting', () => {
    const { outcome, source } = connect();

    source.readyState = 2;
    source.emit('error');

    expect(outcome.error).toBeInstanceOf(SseClosedError);
    expect(source.closed).toBe(true);
  });

  it('fails on a message that is not JSON', () => {
    const { outcome, source } = connect();

    source.emit('update', 'not json');

    expect(outcome.error).toBeInstanceOf(SseParseError);
  });

  it('gives up on a connection that stays silent, even without a close from the server', () => {
    vi.useFakeTimers();
    const { outcome, source } = connect();
    source.emit('open');

    vi.advanceTimersByTime(SSE_STALE_AFTER_MS - 1);
    source.emit('ping', '{}');
    vi.advanceTimersByTime(SSE_STALE_AFTER_MS - 1);
    expect(outcome.error).toBeUndefined();

    vi.advanceTimersByTime(1);
    expect(outcome.error).toBeInstanceOf(SseStaleError);
    expect(source.closed).toBe(true);
    vi.useRealTimers();
  });

  it('stops watching after the subscriber leaves', () => {
    vi.useFakeTimers();
    const { outcome, subscription } = connect();

    subscription.unsubscribe();
    vi.advanceTimersByTime(SSE_STALE_AFTER_MS * 2);

    expect(outcome.error).toBeUndefined();
    vi.useRealTimers();
  });
});
