import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EnvironmentInjector, createEnvironmentInjector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideApi } from '@core/api/provide-api';
import { PageVisibility } from '@core/browser/page-visibility';
import { APP_CONFIG } from '@core/config/app-config';
import { NO_GLOBAL_ERROR, SILENT } from '@core/http/request-options';
import { BehaviorSubject } from 'rxjs';
import { type JobWorker, WorkersStore, reconcileWorkers } from './workers.store';

const INTERVAL_MS = 5_000;

function worker(id: string, overrides: Partial<JobWorker> = {}): JobWorker {
  return {
    id,
    host: id,
    slots: 4,
    runningJobIds: [],
    limits: null,
    lastSeenAt: '2026-12-22T10:00:00Z',
    ...overrides,
  };
}

describe('WorkersStore', () => {
  let visible: BehaviorSubject<boolean>;
  let backend: HttpTestingController;
  let injector: EnvironmentInjector;
  let store: InstanceType<typeof WorkersStore>;

  beforeEach(() => {
    vi.useFakeTimers();
    visible = new BehaviorSubject(true);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideApi(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: INTERVAL_MS },
        },
        { provide: PageVisibility, useValue: { visible$: visible } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    injector = createEnvironmentInjector([WorkersStore], TestBed.inject(EnvironmentInjector));
    store = injector.get(WorkersStore);
    vi.advanceTimersByTime(0);
  });

  afterEach(() => {
    if (!injector.destroyed) {
      injector.destroy();
    }
    backend.verify();
    vi.useRealTimers();
  });

  it('polls at once and then every interval, quietly, never two requests at a time', () => {
    const first = backend.expectOne('/api/workers');
    expect(first.request.context.get(SILENT)).toBe(true);
    expect(first.request.context.get(NO_GLOBAL_ERROR)).toBe(true);
    expect(store.isLoading()).toBe(true);

    vi.advanceTimersByTime(INTERVAL_MS * 3);
    backend.expectNone('/api/workers');
    first.flush([worker('w1')]);
    expect(store.workers()).toEqual([worker('w1')]);
    expect(store.isLoaded()).toBe(true);

    vi.advanceTimersByTime(INTERVAL_MS);
    backend.expectOne('/api/workers').flush([worker('w1')]);
  });

  it('pauses while the tab is hidden and polls at once when it is visible again', () => {
    backend.expectOne('/api/workers').flush([]);

    visible.next(false);
    vi.advanceTimersByTime(INTERVAL_MS * 3);
    backend.expectNone('/api/workers');

    visible.next(true);
    vi.advanceTimersByTime(0);
    backend.expectOne('/api/workers').flush([]);
  });

  it('keeps the last list when a poll fails and recovers on the next one', () => {
    backend.expectOne('/api/workers').flush([worker('w1')]);

    vi.advanceTimersByTime(INTERVAL_MS);
    backend
      .expectOne('/api/workers')
      .flush(null, { status: 503, statusText: 'Service Unavailable' });
    expect(store.error()).not.toBeNull();
    expect(store.workers()).toEqual([worker('w1')]);

    vi.advanceTimersByTime(INTERVAL_MS);
    backend.expectOne('/api/workers').flush([worker('w2')]);
    expect(store.error()).toBeNull();
    expect(store.workers()).toEqual([worker('w2')]);
  });

  it('polls right away on refresh', () => {
    backend.expectOne('/api/workers').flush([]);

    store.refresh();

    backend.expectOne('/api/workers').flush([]);
  });

  it('stops polling when its injector is destroyed, as when the page is left', () => {
    backend.expectOne('/api/workers').flush([]);

    injector.destroy();
    vi.advanceTimersByTime(INTERVAL_MS * 3);

    backend.expectNone('/api/workers');
  });

  it('shows the host column only when some host differs from the worker id', () => {
    backend.expectOne('/api/workers').flush([worker('w1'), worker('w2')]);
    expect(store.showHost()).toBe(false);

    vi.advanceTimersByTime(INTERVAL_MS);
    backend.expectOne('/api/workers').flush([worker('w1'), worker('w2', { host: 'node-1' })]);
    expect(store.showHost()).toBe(true);
  });
});

describe('reconcileWorkers', () => {
  it('returns the previous array when nothing changed', () => {
    const previous = [worker('w1'), worker('w2')];

    expect(reconcileWorkers(previous, [worker('w1'), worker('w2')])).toBe(previous);
  });

  it('keeps unchanged workers by reference and replaces changed ones', () => {
    const previous = [worker('w1'), worker('w2')];

    const next = reconcileWorkers(previous, [
      worker('w1'),
      worker('w2', { lastSeenAt: '2026-12-22T10:00:05Z' }),
    ]);

    expect(next).not.toBe(previous);
    expect(next[0]).toBe(previous[0]);
    expect(next[1]).not.toBe(previous[1]);
  });

  it('notices a change of the running jobs or of the slots', () => {
    const previous = [worker('w1', { runningJobIds: ['a'] })];

    expect(reconcileWorkers(previous, [worker('w1', { runningJobIds: ['a'] })])).toBe(previous);
    expect(reconcileWorkers(previous, [worker('w1', { runningJobIds: ['b'] })])).not.toBe(previous);
    expect(reconcileWorkers(previous, [worker('w1', { runningJobIds: ['a', 'b'] })])).not.toBe(
      previous,
    );
    expect(reconcileWorkers(previous, [worker('w1', { runningJobIds: ['a'], slots: 2 })])).not.toBe(
      previous,
    );
  });

  it('notices added, removed and reordered workers', () => {
    const previous = [worker('w1'), worker('w2')];

    expect(reconcileWorkers(previous, [worker('w1')])).toEqual([worker('w1')]);
    expect(reconcileWorkers(previous, [worker('w2'), worker('w1')])).not.toBe(previous);
  });
});
