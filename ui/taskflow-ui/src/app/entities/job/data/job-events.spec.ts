import { TestBed } from '@angular/core/testing';
import { APP_CONFIG } from '@core/config/app-config';
import { FRAME_SCHEDULER } from '@core/rx/buffer-per-frame';
import { EVENT_SOURCE, type EventSourceLike } from '@core/sse/sse-client';
import { watchState } from '@ngrx/signals';
import { map, merge } from 'rxjs';
import { jobFixture } from '../testing/job-fixtures';
import {
  EVENT_STREAM_CLOSE_DELAY_MS,
  EVENT_STREAM_RECONNECT_DELAY_MS,
  JobEvents,
} from './job-events';
import { JobsStore } from './jobs.store';

class FakeEventSource implements EventSourceLike {
  readyState = 0;
  closed = false;
  private readonly listeners = new Map<string, Set<(event: Event) => void>>();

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

  emit(type: string, data?: unknown): void {
    const event =
      data === undefined ? new Event(type) : new MessageEvent(type, { data: JSON.stringify(data) });
    for (const listener of this.listeners.get(type) ?? []) {
      listener(event);
    }
  }
}

describe('JobEvents', () => {
  const id = jobFixture().id;
  let sources: FakeEventSource[];
  let frames: (() => void)[];
  let events: JobEvents;
  let store: InstanceType<typeof JobsStore>;

  beforeEach(() => {
    vi.useFakeTimers();
    sources = [];
    frames = [];
    TestBed.configureTestingModule({
      providers: [
        { provide: APP_CONFIG, useValue: { apiBaseUrl: '', httpRetryDelaysMs: [] } },
        {
          provide: EVENT_SOURCE,
          useValue: () => {
            const source = new FakeEventSource();
            sources.push(source);
            return source;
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
      ],
    });
    events = TestBed.inject(JobEvents);
    store = TestBed.inject(JobsStore);
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  function nextFrame(): void {
    const pending = frames;
    frames = [];
    for (const frame of pending) {
      frame();
    }
  }

  function lastSource(): FakeEventSource {
    const source = sources.at(-1);
    if (source === undefined) {
      throw new Error('No EventSource was opened');
    }
    return source;
  }

  it('shares one connection between all subscribers and closes it a moment after the last one leaves', () => {
    const first = events.updates$.subscribe();
    const second = events.opened$.subscribe();
    const third = events.unknownJobs$.subscribe();
    expect(sources).toHaveLength(1);

    first.unsubscribe();
    second.unsubscribe();
    third.unsubscribe();
    vi.advanceTimersByTime(EVENT_STREAM_CLOSE_DELAY_MS - 1);
    expect(lastSource().closed).toBe(false);

    const again = events.updates$.subscribe();
    vi.advanceTimersByTime(EVENT_STREAM_CLOSE_DELAY_MS);
    expect(sources).toHaveLength(1);
    expect(lastSource().closed).toBe(false);

    again.unsubscribe();
    vi.advanceTimersByTime(EVENT_STREAM_CLOSE_DELAY_MS);
    expect(lastSource().closed).toBe(true);
  });

  it('applies the events of one frame as one batch and one state change', () => {
    store.upsert([jobFixture(), jobFixture({ id: 'other' })]);
    let changes = -1;
    TestBed.runInInjectionContext(() => {
      watchState(store, () => changes++);
    });
    const batches: unknown[] = [];
    const subscription = events.updates$.subscribe((updates) => batches.push(updates));

    lastSource().emit('job-updated', { jobId: id, status: 'running', attempt: 1, reopens: 0 });
    lastSource().emit('job-updated', { jobId: 'other', status: 'running', attempt: 1, reopens: 0 });
    lastSource().emit('job-updated', { jobId: id, status: 'succeeded', attempt: 1, reopens: 0 });
    expect(changes).toBe(0);
    nextFrame();

    expect(changes).toBe(1);
    expect(batches).toHaveLength(1);
    expect(store.byId(id)?.status).toBe('succeeded');
    expect(store.byId('other')?.status).toBe('running');
    subscription.unsubscribe();
  });

  it('passes run events to their own stream in the same frame batch', () => {
    const runs: unknown[] = [];
    const subscription = events.runUpdates$.subscribe((updates) => runs.push(updates));

    lastSource().emit('run-updated', { runId: 'run-1', status: 'running' });
    lastSource().emit('job-updated', {
      jobId: id,
      status: 'running',
      attempt: 1,
      runId: 'run-1',
      reopens: 0,
    });
    lastSource().emit('run-updated', { runId: 'run-1', status: 'failed' });
    nextFrame();

    expect(runs).toEqual([
      [
        { runId: 'run-1', status: 'running' },
        { runId: 'run-1', status: 'failed' },
      ],
    ]);
    subscription.unsubscribe();
  });

  it('does not take a run event for a job update', () => {
    store.upsert([jobFixture()]);
    const batches: unknown[] = [];
    const unknown: unknown[] = [];
    const subscription = merge(
      events.updates$.pipe(map((updates) => batches.push(updates))),
      events.unknownJobs$.pipe(map((jobs) => unknown.push(jobs))),
    ).subscribe();

    lastSource().emit('run-updated', { runId: 'run-1', status: 'running' });
    nextFrame();

    expect(batches).toHaveLength(0);
    expect(unknown).toHaveLength(0);
    expect(store.byId(id)?.status).toBe('queued');
    subscription.unsubscribe();
  });

  it('reports every (re)connect and updates for unknown jobs', () => {
    const seen: string[] = [];
    const subscription = merge(events.opened$, events.unknownJobs$).subscribe((value) =>
      seen.push(value === undefined ? 'open' : 'unknown'),
    );

    lastSource().emit('open');
    nextFrame();
    lastSource().emit('job-updated', { jobId: 'new', status: 'scheduled', attempt: 0, reopens: 0 });
    nextFrame();
    lastSource().emit('error');
    lastSource().emit('open');
    nextFrame();

    expect(seen).toEqual(['open', 'unknown', 'open']);
    subscription.unsubscribe();
  });

  it('tells a late subscriber right away that the stream is already open', () => {
    const early = events.updates$.subscribe();
    lastSource().emit('open');
    nextFrame();

    let opened = 0;
    const late = events.opened$.subscribe(() => opened++);
    expect(opened).toBe(1);

    lastSource().emit('error');
    lastSource().emit('open');
    nextFrame();
    expect(opened).toBe(2);
    late.unsubscribe();
    early.unsubscribe();
  });

  it('does not report an open stream while it reconnects or after it closed', () => {
    const early = events.updates$.subscribe();
    lastSource().emit('open');
    nextFrame();
    lastSource().emit('error');
    nextFrame();

    let opened = 0;
    const late = events.opened$.subscribe(() => opened++);
    expect(opened).toBe(0);
    late.unsubscribe();

    early.unsubscribe();
    vi.advanceTimersByTime(EVENT_STREAM_CLOSE_DELAY_MS);
    const afterClose = events.opened$.subscribe(() => opened++);
    expect(opened).toBe(0);
    afterClose.unsubscribe();
  });

  it('opens a new connection after the server closes it for good', () => {
    const subscription = events.updates$.subscribe();
    const first = lastSource();

    first.readyState = 2;
    first.emit('error');
    expect(first.closed).toBe(true);
    vi.advanceTimersByTime(EVENT_STREAM_RECONNECT_DELAY_MS);

    expect(sources).toHaveLength(2);
    subscription.unsubscribe();
  });
});
