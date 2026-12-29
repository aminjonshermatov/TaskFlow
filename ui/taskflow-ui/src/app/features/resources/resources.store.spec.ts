import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { EnvironmentInjector, createEnvironmentInjector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideApi } from '@core/api/provide-api';
import { APP_CONFIG } from '@core/config/app-config';
import { TASKFLOW_INTERCEPTORS } from '@core/http/interceptors';
import { Notifier } from '@core/notifications/notifier';
import { JobEvents } from '@entities/job/data/job-events';
import type { JobUpdate } from '@entities/job/model/job';
import { resource } from '@entities/resource/testing/resource-fixtures';
import { Subject } from 'rxjs';
import {
  RESOURCES_PAGE_SIZE,
  RESOURCES_RELOAD_DEBOUNCE_MS,
  RESOURCES_SEARCH_DEBOUNCE_MS,
  ResourcesStore,
} from './resources.store';
import { UploadsStore } from './uploads.store';

describe('ResourcesStore', () => {
  let backend: HttpTestingController;
  let events: { updates$: Subject<readonly JobUpdate[]>; opened$: Subject<void> };
  let uploaded$: Subject<void>;
  let notifier: { error: ReturnType<typeof vi.fn> };
  let injector: EnvironmentInjector;
  let store: InstanceType<typeof ResourcesStore>;

  beforeEach(() => {
    vi.useFakeTimers();
    events = { updates$: new Subject(), opened$: new Subject() };
    uploaded$ = new Subject();
    notifier = { error: vi.fn() };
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
        { provide: UploadsStore, useValue: { uploaded$ } },
        { provide: Notifier, useValue: notifier },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    injector = createEnvironmentInjector([ResourcesStore], TestBed.inject(EnvironmentInjector));
    store = injector.get(ResourcesStore);
  });

  afterEach(() => {
    injector.destroy();
    backend.verify();
    vi.useRealTimers();
  });

  const list = (params: Readonly<Record<string, string>> = {}) =>
    backend.expectOne((request) => {
      if (
        request.url !== '/api/resources' ||
        request.params.get('limit') !== String(RESOURCES_PAGE_SIZE)
      ) {
        return false;
      }
      const keys = request.params.keys().filter((key) => key !== 'limit');
      return (
        keys.length === Object.keys(params).length &&
        keys.every((key) => request.params.get(key) === params[key])
      );
    });

  it('loads the first page and pages by cursor', () => {
    list().flush({ items: [resource('r2')], nextAfter: 'r2' });
    expect(store.items().map((item) => item.id)).toEqual(['r2']);

    store.next();
    list({ after: 'r2' }).flush({ items: [resource('r1')], nextAfter: null });
    expect([store.hasPrevious(), store.hasNext()]).toEqual([true, false]);
  });

  it('searches after a pause and filters by creator from the first page', () => {
    list().flush({ items: [resource('r2')], nextAfter: 'r2' });
    store.next();
    list({ after: 'r2' }).flush({ items: [], nextAfter: null });

    store.search('mod');
    store.search('model');
    vi.advanceTimersByTime(RESOURCES_SEARCH_DEBOUNCE_MS);
    list({ q: 'model' }).flush({ items: [], nextAfter: null });
    expect(store.hasPrevious()).toBe(false);

    store.setCreatedBy('job');
    list({ q: 'model', createdBy: 'job' }).flush({ items: [], nextAfter: null });
  });

  it('reloads the current page quietly after an upload and when a job finishes', () => {
    list().flush({ items: [], nextAfter: null });

    uploaded$.next();
    list().flush({ items: [resource('new')], nextAfter: null });
    expect(store.items().map((item) => item.id)).toEqual(['new']);

    events.updates$.next([{ jobId: 'j', status: 'running', attempt: 1, runId: null, reopens: 0 }]);
    vi.advanceTimersByTime(RESOURCES_RELOAD_DEBOUNCE_MS);
    backend.expectNone('/api/resources');

    events.updates$.next([
      { jobId: 'j', status: 'succeeded', attempt: 1, runId: null, reopens: 0 },
    ]);
    vi.advanceTimersByTime(RESOURCES_RELOAD_DEBOUNCE_MS);
    list().flush({ items: [], nextAfter: null });
  });

  it('removes a deleted resource and shows a refused delete without the global notifier', () => {
    list().flush({ items: [resource('a'), resource('b')], nextAfter: null });

    store.remove('a');
    expect(store.deleting()).toEqual(['a']);
    backend
      .expectOne({ method: 'DELETE', url: '/api/resources/a' })
      .flush(null, { status: 204, statusText: 'No Content' });
    expect(store.items().map((item) => item.id)).toEqual(['b']);
    list().flush({ items: [resource('b')], nextAfter: null });

    store.remove('b');
    backend
      .expectOne({ method: 'DELETE', url: '/api/resources/b' })
      .flush({ title: 'needed' }, { status: 409, statusText: 'Conflict' });
    expect(store.actionError()).not.toBeNull();
    expect(store.deleting()).toEqual([]);
    expect(notifier.error).not.toHaveBeenCalled();
  });
});
