import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EnvironmentInjector, createEnvironmentInjector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideApi } from '@core/api/provide-api';
import { APP_CONFIG } from '@core/config/app-config';
import { TASKFLOW_INTERCEPTORS } from '@core/http/interceptors';
import { SILENT } from '@core/http/request-options';
import { Notifier } from '@core/notifications/notifier';
import { JobEvents, type RunUpdate } from '@entities/job/data/job-events';
import type { RunSummary } from '@entities/run/model/run';
import { Subject } from 'rxjs';
import { RUNS_PAGE_SIZE, RunsStore } from './runs.store';

function summary(id: string): RunSummary {
  return {
    id,
    name: null,
    status: 'running',
    createdAt: '2026-12-28T10:00:00Z',
    finishedAt: null,
    taskCount: 2,
    taskStatusCounts: { running: 1, blocked: 1 },
  };
}

describe('RunsStore', () => {
  let backend: HttpTestingController;
  let events: { runUpdates$: Subject<readonly RunUpdate[]>; opened$: Subject<void> };
  let injector: EnvironmentInjector;
  let store: InstanceType<typeof RunsStore>;

  beforeEach(() => {
    events = { runUpdates$: new Subject(), opened$: new Subject() };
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
        { provide: Notifier, useValue: { error: vi.fn() } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    injector = createEnvironmentInjector([RunsStore], TestBed.inject(EnvironmentInjector));
    store = injector.get(RunsStore);
  });

  afterEach(() => {
    injector.destroy();
    backend.verify();
  });

  const page = (after?: string) =>
    backend.expectOne(
      (request) =>
        request.url === '/api/runs' &&
        request.params.get('limit') === String(RUNS_PAGE_SIZE) &&
        request.params.get('after') === (after ?? null),
    );

  it('loads the first page and pages forward and back by cursor', () => {
    page().flush({ items: [summary('r2')], nextAfter: 'r2' });
    expect(store.items().map((run) => run.id)).toEqual(['r2']);
    expect(store.hasNext()).toBe(true);

    store.next();
    page('r2').flush({ items: [summary('r1')], nextAfter: null });
    expect(store.hasPrevious()).toBe(true);
    expect(store.hasNext()).toBe(false);

    store.previous();
    page().flush({ items: [summary('r2')], nextAfter: 'r2' });
    expect(store.page()).toBe(1);
  });

  it('keeps a page change loud when a run event interrupts it', () => {
    page().flush({ items: [summary('r2')], nextAfter: 'r2' });

    store.next();
    const paging = page('r2');
    events.runUpdates$.next([{ runId: 'r2', status: 'succeeded' }]);

    expect(paging.cancelled).toBe(true);
    const replaced = page('r2');
    expect(replaced.request.context.get(SILENT)).toBe(false);
    replaced.flush({ items: [summary('r1')], nextAfter: null });

    events.runUpdates$.next([{ runId: 'r1', status: 'succeeded' }]);
    const quiet = page('r2');
    expect(quiet.request.context.get(SILENT)).toBe(true);
    quiet.flush({ items: [summary('r1')], nextAfter: null });
  });

  it('reloads the current page quietly on run events and on (re)connect', () => {
    page().flush({ items: [summary('r1')], nextAfter: null });

    events.runUpdates$.next([{ runId: 'r1', status: 'succeeded' }]);
    const reload = page();
    expect(reload.request.context.get(SILENT)).toBe(true);
    reload.flush({ items: [{ ...summary('r1'), status: 'succeeded' }], nextAfter: null });
    expect(store.items()[0]?.status).toBe('succeeded');

    events.opened$.next();
    page().flush({ items: [summary('r1')], nextAfter: null });
  });
});
