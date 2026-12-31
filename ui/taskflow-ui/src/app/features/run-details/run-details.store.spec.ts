import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideApi } from '@core/api/provide-api';
import { APP_CONFIG } from '@core/config/app-config';
import { TASKFLOW_INTERCEPTORS } from '@core/http/interceptors';
import { Notifier } from '@core/notifications/notifier';
import { JobEvents, type RunUpdate } from '@entities/job/data/job-events';
import type { JobUpdate } from '@entities/job/model/job';
import { RunLayoutEngine } from '@entities/run/data/run-layout-engine';
import type { Run } from '@entities/run/model/run';
import type { RunLayout } from '@entities/run/model/run-layout';
import { Subject } from 'rxjs';
import { RunDetailsStore } from './run-details.store';

const RUN_ID = '0194f3a2-0000-7000-8000-0000000000aa';
const LAYOUT: RunLayout = { width: 10, height: 10, nodes: [], edges: [] };

function run(overrides: Partial<Run> = {}): Run {
  return {
    id: RUN_ID,
    name: 'nightly',
    status: 'running',
    createdAt: '2026-12-28T10:00:00Z',
    finishedAt: null,
    priority: 'normal',
    tasks: [
      {
        jobId: 'a',
        key: 'fetch',
        name: 'fetch',
        status: 'running',
        triggerRule: 'all_success',
        currentAttempt: 1,
        reopens: 0,
        outputs: [],
      },
      {
        jobId: 'b',
        key: 'build',
        name: 'build',
        status: 'blocked',
        triggerRule: 'all_success',
        currentAttempt: 0,
        reopens: 0,
        outputs: [],
      },
    ],
    edges: [['fetch', 'build']],
    ...overrides,
  };
}

describe('RunDetailsStore', () => {
  let backend: HttpTestingController;
  let events: {
    updates$: Subject<readonly JobUpdate[]>;
    runUpdates$: Subject<readonly RunUpdate[]>;
    opened$: Subject<void>;
  };
  let layouts: { layout: ReturnType<typeof vi.fn> };
  let store: InstanceType<typeof RunDetailsStore>;

  beforeEach(() => {
    events = { updates$: new Subject(), runUpdates$: new Subject(), opened$: new Subject() };
    layouts = { layout: vi.fn(() => Promise.resolve(LAYOUT)) };
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([...TASKFLOW_INTERCEPTORS])),
        provideHttpClientTesting(),
        provideApi(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 5_000 },
        },
        { provide: JobEvents, useValue: events },
        { provide: RunLayoutEngine, useValue: layouts },
        { provide: Notifier, useValue: { error: vi.fn() } },
        RunDetailsStore,
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    store = TestBed.inject(RunDetailsStore);
  });

  afterEach(() => {
    backend.verify();
  });

  async function showLoaded(): Promise<void> {
    store.show(signal(RUN_ID));
    TestBed.tick();
    backend.expectOne(`/api/runs/${RUN_ID}`).flush(run());
    await Promise.resolve();
    await Promise.resolve();
  }

  it('loads the run and lays its graph out once', async () => {
    await showLoaded();

    expect(store.run()?.name).toBe('nightly');
    expect(store.layout()).toBe(LAYOUT);
    expect(layouts.layout).toHaveBeenCalledTimes(1);
    expect(store.statusByJob().get('b')).toBe('blocked');
  });

  it('applies task events of this run and ignores those of other runs', async () => {
    await showLoaded();
    const before = store.run();

    events.updates$.next([
      { jobId: 'b', status: 'running', attempt: 3, runId: 'other', reopens: 0 },
    ]);
    expect(store.run()).toBe(before);

    events.updates$.next([{ jobId: 'b', status: 'queued', attempt: 1, runId: RUN_ID, reopens: 0 }]);
    expect(store.statusByJob().get('b')).toBe('queued');
    expect(layouts.layout).toHaveBeenCalledTimes(1);
  });

  it('refetches quietly on every (re)connect and when the run finishes', async () => {
    await showLoaded();

    events.opened$.next();
    backend.expectOne(`/api/runs/${RUN_ID}`).flush(run());

    events.runUpdates$.next([{ runId: RUN_ID, status: 'failed' }]);
    expect(store.run()?.status).toBe('failed');
    backend
      .expectOne(`/api/runs/${RUN_ID}`)
      .flush(run({ status: 'failed', finishedAt: '2026-12-28T10:05:00Z' }));
    expect(store.run()?.finishedAt).toBe('2026-12-28T10:05:00Z');
    expect(store.canCancel()).toBe(false);
  });

  it('does not let an older snapshot undo a newer event and keeps names stable', async () => {
    await showLoaded();
    const names = store.names();

    events.opened$.next();
    const reload = backend.expectOne(`/api/runs/${RUN_ID}`);
    events.updates$.next([
      { jobId: 'a', status: 'succeeded', attempt: 1, runId: RUN_ID, reopens: 0 },
    ]);
    reload.flush(run());

    expect(store.statusByJob().get('a')).toBe('succeeded');
    expect(store.names()).toBe(names);
  });

  it('refetches once more when the run finishes during a refetch', async () => {
    await showLoaded();

    events.opened$.next();
    const early = backend.expectOne(`/api/runs/${RUN_ID}`);
    events.runUpdates$.next([{ runId: RUN_ID, status: 'failed' }]);

    expect(early.cancelled).toBe(true);
    backend
      .expectOne(`/api/runs/${RUN_ID}`)
      .flush(run({ status: 'failed', finishedAt: '2026-12-28T10:05:00Z' }));
    expect(store.run()?.finishedAt).toBe('2026-12-28T10:05:00Z');
  });

  it('cancels once and remembers that the cancel was requested', async () => {
    await showLoaded();

    store.cancel();
    store.cancel();
    backend
      .expectOne({ method: 'POST', url: `/api/runs/${RUN_ID}/cancel` })
      .flush(null, { status: 202, statusText: 'Accepted' });

    expect(store.cancelState()).toBe('requested');
    expect(store.canCancel()).toBe(false);
  });
});
