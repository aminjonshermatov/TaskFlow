import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import type { JobLogLineHttpResponse } from '@core/api/generated/models/job-log-line-http-response';
import { provideApi } from '@core/api/provide-api';
import type { JobLogStreamMessages } from '@core/api/sse-streams';
import { APP_CONFIG } from '@core/config/app-config';
import { TASKFLOW_INTERCEPTORS } from '@core/http/interceptors';
import { Notifier } from '@core/notifications/notifier';
import { FRAME_SCHEDULER } from '@core/rx/buffer-per-frame';
import { SseClient, type SseNotification, SseStaleError } from '@core/sse/sse-client';
import { Observable, type Subscriber } from 'rxjs';
import { LOG_STREAM_RETRY_MS, LogStore, WINDOW_LINES } from './log.store';
import { MAX_LOG_LINES } from '../../model/log-window';

const ID = '0194f3a2-0000-7000-8000-0000000000e1';

type Notification = SseNotification<JobLogStreamMessages>;

function line(attempt: number, seq: number): JobLogLineHttpResponse {
  return {
    attempt,
    seq,
    stream: 'stdout',
    ts: '2026-12-22T10:00:00Z',
    text: `${String(attempt)}.${String(seq)}`,
  };
}

function lines(attempt: number, from: number, to: number): JobLogLineHttpResponse[] {
  return Array.from({ length: to - from + 1 }, (_, index) => line(attempt, from + index));
}

function log(attempt: number, firstSeq: number, count: number): Notification {
  return {
    type: 'message',
    event: 'log',
    data: {
      attempt,
      firstSeq,
      lines: Array.from({ length: count }, (_, index) => ({
        stream: 'stdout' as const,
        ts: '2026-12-22T10:00:00Z',
        text: `${String(attempt)}.${String(firstSeq + index)}`,
      })),
    },
  };
}

describe('LogStore', () => {
  let backend: HttpTestingController;
  let connections: Subscriber<Notification>[];
  let frames: (() => void)[];
  let store: InstanceType<typeof LogStore>;

  beforeEach(() => {
    connections = [];
    frames = [];
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([...TASKFLOW_INTERCEPTORS])),
        provideHttpClientTesting(),
        provideApi(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 5_000 },
        },
        { provide: Notifier, useValue: { error: vi.fn() } },
        {
          provide: SseClient,
          useValue: {
            connect: () =>
              new Observable<Notification>((subscriber) => {
                connections.push(subscriber);
              }),
          },
        },
        {
          provide: FRAME_SCHEDULER,
          useValue: (callback: () => void) => {
            frames.push(callback);
            return () => {
              frames = frames.filter((frame) => frame !== callback);
            };
          },
        },
        LogStore,
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    store = TestBed.inject(LogStore);
  });

  afterEach(() => {
    backend.verify();
    vi.useRealTimers();
  });

  const connection = (): Subscriber<Notification> => {
    const current = connections.at(-1);
    if (current === undefined) {
      throw new Error('no SSE connection');
    }
    return current;
  };

  const frame = async (): Promise<void> => {
    const pending = frames;
    frames = [];
    for (const callback of pending) {
      callback();
    }
    await Promise.resolve();
  };

  const pageRequest = () => backend.expectOne((request) => request.url === `/api/jobs/${ID}/logs`);

  const keys = (): string[] =>
    store.window().lines.map((item) => `${String(item.attempt)}:${String(item.seq)}`);

  const settle = async (): Promise<void> => {
    for (let i = 0; i < 5; i++) {
      await Promise.resolve();
    }
  };

  async function openWith(
    history: JobLogLineHttpResponse[],
    nextBefore: { attempt: number; seq: number } | null = null,
  ) {
    store.show(ID);
    store.setLastAttempt(1);
    store.selectAttempt(1);
    connection().next({ type: 'open' });
    await frame();
    pageRequest().flush({ lines: history, nextBefore });
    await settle();
  }

  it('opens the stream first and asks for history only after it is open', async () => {
    store.show(ID);
    store.selectAttempt(1);
    expect(connections).toHaveLength(1);
    backend.expectNone(`/api/jobs/${ID}/logs`);

    connection().next({ type: 'open' });
    connection().next(log(1, 3, 3));
    await frame();
    const request = pageRequest();
    expect(request.request.params.get('beforeAttempt')).toBe('2');
    expect(request.request.params.get('beforeSeq')).toBe('0');
    request.flush({ lines: lines(1, 0, 4), nextBefore: null });
    await settle();

    expect(keys()).toEqual(['1:0', '1:1', '1:2', '1:3', '1:4', '1:5']);
    expect(store.window().historyDone).toBe(true);
  });

  it('applies SSE batches once per frame, not per event', async () => {
    await openWith([]);
    connection().next(log(1, 0, 2));
    connection().next(log(1, 2, 2));
    expect(keys()).toEqual([]);

    await frame();

    expect(keys()).toEqual(['1:0', '1:1', '1:2', '1:3']);
  });

  it('keeps every line when one frame is flushed twice around a reconnect', async () => {
    await openWith([]);
    connection().next(log(1, 0, 2));
    connection().next({ type: 'reconnecting' });
    connection().next(log(1, 2, 2));
    await frame();

    expect(keys()).toEqual(['1:0', '1:1', '1:2', '1:3']);
  });

  it('shows the end of the stream with the final status', async () => {
    await openWith(lines(1, 0, 1));
    connection().next({
      type: 'message',
      event: 'end',
      data: { status: 'succeeded', reason: 'completed' },
    });
    await frame();

    expect(store.endStatus()).toBe('succeeded');
    expect(store.rows().at(-1)?.kind).toBe('end');
  });

  it('reconnects after the watchdog fires and reads back to the gap without duplicates', async () => {
    vi.useFakeTimers();
    await openWith(lines(1, 0, 4), { attempt: 1, seq: 0 });
    store.setFollowing(true);

    connection().error(new SseStaleError('silent'));
    vi.advanceTimersByTime(LOG_STREAM_RETRY_MS);
    expect(connections).toHaveLength(2);
    connection().next({ type: 'open' });
    connection().next(log(1, 9, 2));
    await frame();

    const newest = pageRequest();
    expect(newest.request.params.get('beforeAttempt')).toBe('2');
    newest.flush({ lines: lines(1, 3, 8), nextBefore: { attempt: 1, seq: 3 } });
    await settle();

    expect(keys()).toEqual(lines(1, 0, 10).map((item) => `1:${String(item.seq)}`));
  });

  it('keeps a detached view still on reconnect and fills the gap on follow', async () => {
    vi.useFakeTimers();
    await openWith([]);
    store.setFollowing(false);
    store.setEvictSide('bottom');
    connection().next(log(1, 0, 10_001));
    await frame();
    expect(store.window().atTail).toBe(false);

    connection().error(new SseStaleError('silent'));
    vi.advanceTimersByTime(LOG_STREAM_RETRY_MS);
    connection().next({ type: 'open' });
    connection().next(log(1, 10_050, 2));
    await frame();
    backend.expectNone(`/api/jobs/${ID}/logs`);
    expect(store.window().atTail).toBe(false);
    expect(store.following()).toBe(false);

    store.follow();
    const newest = pageRequest();
    expect(newest.request.params.get('beforeAttempt')).toBe('2');
    newest.flush({ lines: lines(1, 9_990, 10_049), nextBefore: { attempt: 1, seq: 9_990 } });
    await settle();

    const window = store.window();
    expect(window.atTail).toBe(true);
    expect(window.lines.at(-1)?.seq).toBe(10_051);
    expect(
      window.lines.every(
        (item, index) => index === 0 || item.seq === (window.lines[index - 1]?.seq ?? 0) + 1,
      ),
    ).toBe(true);
  });

  it('loads an older page before the first line and stops at the start of the archive', async () => {
    await openWith(lines(1, 500, 999), { attempt: 1, seq: 500 });

    void store.loadOlder();
    const request = pageRequest();
    expect(request.request.params.get('beforeAttempt')).toBe('1');
    expect(request.request.params.get('beforeSeq')).toBe('500');
    request.flush({ lines: lines(1, 0, 499), nextBefore: null });
    await settle();

    expect(store.window().lines).toHaveLength(1_000);
    expect(store.window().historyDone).toBe(true);
    void store.loadOlder();
    backend.expectNone(`/api/jobs/${ID}/logs`);
  });

  it('counts new lines while the user reads above and resets on follow', async () => {
    await openWith(lines(1, 0, 1));
    store.setFollowing(false);

    connection().next(log(1, 2, 3));
    await frame();
    expect(store.newCount()).toBe(3);

    store.follow();
    expect(store.newCount()).toBe(0);
    expect(store.following()).toBe(true);
  });

  it('shows a history error and retries on demand', async () => {
    store.show(ID);
    store.selectAttempt(1);
    connection().next({ type: 'open' });
    await frame();
    pageRequest().flush(null, { status: 503, statusText: 'Service Unavailable' });
    await settle();
    expect(store.historyError()).not.toBeNull();

    store.retryHistory();
    pageRequest().flush({ lines: lines(1, 0, 0), nextBefore: null });
    await settle();

    expect(store.historyError()).toBeNull();
    expect(keys()).toEqual(['1:0']);
  });

  it('shows only the selected attempt and stops history at its first line', async () => {
    store.show(ID);
    store.setLastAttempt(2);
    store.selectAttempt(2);
    connection().next({ type: 'open' });
    connection().next(log(1, 9, 1));
    connection().next(log(2, 3, 2));
    await frame();
    pageRequest().flush({
      lines: [...lines(1, 8, 9), ...lines(2, 0, 2)],
      nextBefore: { attempt: 1, seq: 8 },
    });
    await settle();

    expect(keys()).toEqual(['2:0', '2:1', '2:2', '2:3', '2:4']);
    expect(store.window().historyDone).toBe(true);
    expect(store.latestSeen()).toBe(2);
  });

  it('switches to another attempt with its own history and recent live lines', async () => {
    await openWith(lines(1, 0, 1));
    store.setLastAttempt(2);
    connection().next(log(2, 0, 2));
    await frame();
    expect(keys()).toEqual(['1:0', '1:1']);

    store.selectAttempt(2);
    const request = pageRequest();
    expect(request.request.params.get('beforeAttempt')).toBe('3');
    request.flush({ lines: lines(1, 0, 1), nextBefore: null });
    await settle();

    expect(keys()).toEqual(['2:0', '2:1']);
    expect(store.rows().some((row) => row.kind === 'end')).toBe(false);
  });

  it('shows the end marker only on the last attempt', async () => {
    await openWith(lines(1, 0, 0));
    store.setLastAttempt(2);
    connection().next({
      type: 'message',
      event: 'end',
      data: { status: 'failed', reason: 'completed' },
    });
    await frame();

    expect(store.rows().at(-1)?.kind).toBe('line');
  });

  it('keeps the window within the budget left after the recent buffer', async () => {
    await openWith([]);

    connection().next(log(1, 0, 12_000));
    await frame();

    expect(store.lineCount()).toBeLessThanOrEqual(WINDOW_LINES);
    expect(store.linesInMemory()).toBeLessThanOrEqual(MAX_LOG_LINES);
  });

  it('does not lose fresh lines of an attempt when switching away and back', async () => {
    await openWith(lines(1, 0, 1));
    connection().next(log(1, 2, 2));
    await frame();

    store.setLastAttempt(2);
    store.selectAttempt(2);
    pageRequest().flush({ lines: [], nextBefore: null });
    await settle();
    store.selectAttempt(1);
    pageRequest().flush({ lines: lines(1, 0, 1), nextBefore: null });
    await settle();

    expect(keys()).toEqual(['1:0', '1:1', '1:2', '1:3']);
  });

  it('keeps each line once: the shown attempt leaves the buffer, others stay in it', async () => {
    await openWith(lines(1, 0, 1));
    connection().next(log(1, 2, 2));
    await frame();

    store.setLastAttempt(2);
    store.selectAttempt(2);
    pageRequest().flush({ lines: [], nextBefore: null });
    await settle();
    connection().next(log(2, 0, 3));
    await frame();
    expect(store.linesInMemory()).toBe(4 + 3);

    store.selectAttempt(1);
    pageRequest().flush({ lines: lines(1, 0, 1), nextBefore: null });
    await settle();

    expect(store.lineCount()).toBe(4);
    expect(store.linesInMemory()).toBe(4 + 3);
  });

  it('keeps the recent lines of an attempt until its catch-up succeeds', async () => {
    await openWith(lines(1, 0, 1));
    connection().next(log(1, 2, 2));
    await frame();

    store.setLastAttempt(2);
    store.selectAttempt(2);
    pageRequest().flush({ lines: [], nextBefore: null });
    await settle();
    store.selectAttempt(1);
    pageRequest().flush(null, { status: 503, statusText: 'Service Unavailable' });
    await settle();

    expect(store.lineCount()).toBe(0);
    expect(store.linesInMemory()).toBe(4);
    store.retryHistory();
    pageRequest().flush({ lines: lines(1, 0, 1), nextBefore: null });
    await settle();
    expect(keys()).toEqual(['1:0', '1:1', '1:2', '1:3']);
    expect(store.linesInMemory()).toBe(4);
  });

  it('closes the stream when the job changes', async () => {
    await openWith([]);
    const first = connection();

    store.show('0194f3a2-0000-7000-8000-0000000000e2');

    expect(first.closed).toBe(true);
    expect(connections).toHaveLength(2);
    expect(store.window().lines).toEqual([]);
  });
});
