import { Clipboard, type PendingCopy } from '@angular/cdk/clipboard';
import { Location } from '@angular/common';
import type { HttpRequest } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { LOCALE_ID } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import type { JobPageHttpResponse } from '@core/api/generated/models/job-page-http-response';
import { PageVisibility } from '@core/browser/page-visibility';
import { APP_CONFIG } from '@core/config/app-config';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { API_ERROR_MESSAGES } from '@core/http/api-error';
import { Notifier } from '@core/notifications/notifier';
import { provideIcons } from '@core/icons/icons';
import { JobEvents } from '@entities/job/data/job-events';
import { JobsStore } from '@entities/job/data/jobs.store';
import type { JobUpdate } from '@entities/job/model/job';
import { jobFixture, updateFixture } from '@entities/job/testing/job-fixtures';
import { COPIED_FEEDBACK_MS } from '@shared/ui/copied-feedback';
import { BehaviorSubject, Subject } from 'rxjs';
import {
  JobListStore,
  RELOAD_AFTER_HIDDEN_MS,
  RELOAD_DEBOUNCE_MS,
  SEARCH_DEBOUNCE_MS,
} from './job-list.store';
import JobsPage from './jobs-page';

function page(ids: readonly string[], nextAfter: string | null = null): JobPageHttpResponse {
  return { items: ids.map((id) => jobFixture({ id, status: 'running' })), nextAfter };
}

const afterDebounce = (): Promise<void> =>
  new Promise((resolve) => setTimeout(resolve, RELOAD_DEBOUNCE_MS + 20));

describe('JobsPage', () => {
  let backend: HttpTestingController;
  let events: {
    opened$: Subject<void>;
    updates$: Subject<readonly JobUpdate[]>;
    unknownJobs$: Subject<readonly JobUpdate[]>;
  };
  let visible$: BehaviorSubject<boolean>;
  let notifier: { error: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    events = { opened$: new Subject(), updates$: new Subject(), unknownJobs$: new Subject() };
    visible$ = new BehaviorSubject(true);
    notifier = { error: vi.fn() };
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'jobs', component: JobsPage }]),
        provideTaskFlowHttp(),
        provideHttpClientTesting(),
        provideIcons(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 5_000 },
        },
        { provide: JobEvents, useValue: events },
        { provide: PageVisibility, useValue: { visible$ } },
        { provide: Notifier, useValue: notifier },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    backend.verify();
  });

  const listRequest =
    (after: string | null) =>
    (request: HttpRequest<unknown>): boolean =>
      request.url === '/api/jobs' && request.params.get('after') === after;

  async function open(url: string) {
    const harness = await RouterTestingHarness.create(url);
    const store = harness.routeDebugElement?.injector.get(JobListStore);
    if (store === undefined) {
      throw new Error('JobsPage did not render');
    }
    const settle = async (): Promise<void> => {
      await harness.fixture.whenStable();
    };
    const element = (): HTMLElement => {
      const native = harness.routeNativeElement;
      if (native === null) {
        throw new Error('JobsPage did not render');
      }
      return native;
    };
    return { harness, store, settle, element };
  }

  it('loads the page that the URL describes and renders one row per job', async () => {
    const { store, settle, element } = await open('/jobs?status=running&limit=25');

    const request = backend.expectOne(listRequest(null));
    expect(request.request.params.get('status')).toBe('running');
    expect(request.request.params.get('limit')).toBe('25');
    request.flush(page(['j1', 'j2'], 'j2'));
    await settle();

    expect(element().querySelectorAll('tf-job-row')).toHaveLength(2);
    expect(TestBed.inject(JobsStore).byId('j1')).toBeDefined();
    expect(store.rangeStart()).toBe(1);
    expect(store.rangeEnd()).toBe(2);
    expect(store.range()).toEqual({ start: 1, end: 2 });
  });

  it('marks only the jobs whose priority is not the usual one', async () => {
    const { settle, element } = await open('/jobs');

    backend.expectOne(listRequest(null)).flush({
      items: [jobFixture({ id: 'j1', priority: 'high' }), jobFixture({ id: 'j2' })],
      nextAfter: null,
    });
    await settle();

    const rows = [...element().querySelectorAll('tf-job-row')];
    expect(rows.map((row) => row.querySelector('.tf-job-priority--high') !== null)).toEqual([
      true,
      false,
    ]);
  });

  it('pages forward and back by remembered cursors', async () => {
    const { store, settle } = await open('/jobs?limit=25');
    backend.expectOne(listRequest(null)).flush(page(['j3', 'j2'], 'j2'));
    await settle();

    store.next();
    await settle();
    backend.expectOne(listRequest('j2')).flush(page(['j1'], null));
    await settle();
    expect(store.query().after).toBe('j2');
    expect(store.cursors()).toEqual([null]);
    expect(store.rangeStart()).toBe(26);
    expect(store.nextAfter()).toBeNull();

    store.previous();
    await settle();
    backend.expectOne(listRequest(null)).flush(page(['j3', 'j2'], 'j2'));
    await settle();
    expect(store.query().after).toBeNull();
    expect(store.rangeStart()).toBe(1);
  });

  it('restores the page and its cursors on browser back', async () => {
    const { store, settle } = await open('/jobs');
    TestBed.inject(Router).setUpLocationChangeListener();
    backend.expectOne(listRequest(null)).flush(page(['j3'], 'j3'));
    await settle();
    store.next();
    await settle();
    backend.expectOne(listRequest('j3')).flush(page(['j2'], 'j2'));
    await settle();
    store.next();
    await settle();
    backend.expectOne(listRequest('j2')).flush(page(['j1'], null));
    await settle();

    TestBed.inject(Location).back();
    await new Promise((resolve) => setTimeout(resolve, 20));
    await settle();
    backend.expectOne(listRequest('j3')).flush(page(['j2'], 'j2'));
    await settle();

    expect(store.query().after).toBe('j3');
    expect(store.cursors()).toEqual([null]);
  });

  it('sends Back to the first page when opened by a link without a cursor stack', async () => {
    const { store, settle } = await open('/jobs?after=j9');
    backend.expectOne(listRequest('j9')).flush(page(['j8'], null));
    await settle();
    expect(store.rangeStart()).toBeNull();

    store.previous();
    await settle();

    backend.expectOne(listRequest(null)).flush(page(['j10'], null));
  });

  it('shows the page size from the URL and changes it from the select', async () => {
    const { settle, element } = await open('/jobs?limit=100');
    backend.expectOne(listRequest(null)).flush(page([], null));
    await settle();

    const select = element().querySelector('select');
    expect(select?.value).toBe('100');

    if (select !== null) {
      select.value = '25';
      select.dispatchEvent(new Event('change'));
    }
    await settle();

    expect(backend.expectOne(listRequest(null)).request.params.get('limit')).toBe('25');
    expect(element().querySelector('select')?.value).toBe('25');
  });

  it('drops a pending reload when the user navigates away from the page', async () => {
    const { store, settle } = await open('/jobs');
    backend.expectOne(listRequest(null)).flush(page(['j2'], 'j2'));
    await settle();

    events.unknownJobs$.next([updateFixture('j9', 'scheduled', 0)]);
    store.next();
    await settle();
    backend.expectOne(listRequest('j2')).flush(page(['j1'], null));
    await afterDebounce();

    backend.expectNone('/api/jobs');
  });

  it('copies the full id on a click and says so for a moment', async () => {
    const copy = vi.fn(() => true);
    const beginCopy = vi.spyOn(TestBed.inject(Clipboard), 'beginCopy').mockReturnValue({
      copy,
      destroy: vi.fn(),
    } as unknown as PendingCopy);
    const { settle, element } = await open('/jobs');
    backend.expectOne(listRequest(null)).flush(page(['j1'], null));
    await settle();
    const id = (): HTMLButtonElement | null =>
      element().querySelector<HTMLButtonElement>('.tf-job-row__id');

    id()?.click();
    await settle();

    expect(beginCopy).toHaveBeenCalledWith('j1');
    expect(copy).toHaveBeenCalledOnce();
    expect(id()?.classList).toContain('tf-job-row__id--copied');
    await new Promise((resolve) => setTimeout(resolve, COPIED_FEEDBACK_MS + 20));
    await settle();
    expect(id()?.classList).not.toContain('tf-job-row__id--copied');
  });

  it('returns to the first page when the filter or the page size changes', async () => {
    const { store, settle } = await open('/jobs?after=j9');
    backend.expectOne(listRequest('j9')).flush(page([], null));
    await settle();

    store.toggleStatus('failed');
    await settle();
    expect(backend.expectOne(listRequest(null)).request.params.get('status')).toBe('failed');

    store.setLimit(100);
    await settle();
    const resized = backend.expectOne(listRequest(null));
    expect(resized.request.params.get('limit')).toBe('100');
    expect(resized.request.params.get('status')).toBe('failed');
  });

  it('sends every filter to the server and keeps them in the address', async () => {
    const { store, settle } = await open('/jobs');
    backend.expectOne(listRequest(null)).flush(page([], null));
    await settle();

    store.toggleStatus('running');
    await settle();
    backend.expectOne(listRequest(null)).flush(page([], null));
    store.toggleStatus('failed');
    await settle();
    backend.expectOne(listRequest(null)).flush(page([], null));
    store.addTag('Nightly');
    await settle();
    backend.expectOne(listRequest(null)).flush(page([], null));
    store.setCreated('2026-12-01T00:00:00.000Z', null);
    await settle();

    const request = backend.expectOne(listRequest(null));
    expect(request.request.params.getAll('status')).toEqual(['running', 'failed']);
    expect(request.request.params.getAll('tag')).toEqual(['nightly']);
    expect(request.request.params.get('createdFrom')).toBe('2026-12-01T00:00:00.000Z');
    request.flush(page([], null));
    expect(TestBed.inject(Router).url).toBe(
      '/jobs?status=running&status=failed&tag=nightly&createdFrom=2026-12-01T00:00:00.000Z',
    );

    store.resetFilter();
    await settle();
    const reset = backend.expectOne(listRequest(null));
    expect(reset.request.params.keys()).toEqual(['standalone', 'limit']);
    reset.flush(page([], null));
  });

  it('searches once the typing pauses, not on every key', async () => {
    const { store, settle } = await open('/jobs');
    backend.expectOne(listRequest(null)).flush(page([], null));
    await settle();

    store.search('b');
    store.search('ba');
    store.search(' backup ');
    backend.expectNone(listRequest(null));
    await new Promise((resolve) => setTimeout(resolve, SEARCH_DEBOUNCE_MS + 50));
    await settle();

    const request = backend.expectOne(listRequest(null));
    expect(request.request.params.get('q')).toBe('backup');
    request.flush(page([], null));
  });

  it('reloads the first page for a new job, but only counts it on later pages', async () => {
    const { store, settle } = await open('/jobs');
    backend.expectOne(listRequest(null)).flush(page(['j2'], 'j2'));
    await settle();

    events.unknownJobs$.next([updateFixture('j9', 'scheduled', 0)]);
    await afterDebounce();
    backend.expectOne(listRequest(null)).flush(page(['j9', 'j2'], 'j2'));
    await settle();

    store.next();
    await settle();
    backend.expectOne(listRequest('j2')).flush(page(['j1'], null));
    await settle();
    events.unknownJobs$.next([updateFixture('j10', 'scheduled', 0)]);
    events.unknownJobs$.next([updateFixture('j10', 'queued', 1)]);
    await afterDebounce();

    backend.expectNone(listRequest('j2'));
    expect(store.newCount()).toBe(1);
  });

  it('formats the count of new jobs for the locale', async () => {
    const { settle, element } = await open('/jobs?after=j2');
    backend.expectOne(listRequest('j2')).flush(page(['j1'], null));
    await settle();

    events.unknownJobs$.next(
      Array.from({ length: 1_200 }, (_, index) =>
        updateFixture(`n${String(index)}`, 'scheduled', 0),
      ),
    );
    await settle();

    const notice = element().querySelector('.tf-jobs__notice--new')?.textContent ?? '';
    expect(notice).toContain(new Intl.NumberFormat(TestBed.inject(LOCALE_ID)).format(1_200));
    expect(notice).not.toContain('1200');
  });

  it('ignores new jobs that do not match the filter', async () => {
    await open('/jobs?status=failed');
    backend.expectOne(listRequest(null)).flush(page([], null));

    events.unknownJobs$.next([updateFixture('j9', 'scheduled', 0)]);
    await afterDebounce();

    backend.expectNone('/api/jobs');
  });

  it('reloads once when visible jobs finish, so finishedAt is fresh', async () => {
    const { settle } = await open('/jobs');
    backend.expectOne(listRequest(null)).flush(page(['j1', 'j2'], null));
    await settle();

    events.updates$.next([updateFixture('j1', 'queued', 1)]);
    await afterDebounce();
    backend.expectNone('/api/jobs');

    events.updates$.next([updateFixture('j1', 'succeeded', 1)]);
    events.updates$.next([updateFixture('j2', 'failed', 1)]);
    await afterDebounce();
    backend.expectOne(listRequest(null)).flush(page(['j1', 'j2'], null));
  });

  it('reloads the current page whenever the event stream (re)opens after a load', async () => {
    const { store, settle } = await open('/jobs?after=j5');
    backend.expectOne(listRequest('j5')).flush(page(['j4'], null));
    await settle();

    events.opened$.next();
    await afterDebounce();

    backend.expectOne(listRequest('j5')).flush(page(['j4'], null));
    expect(store.query().after).toBe('j5');
  });

  it('dims a row that no longer matches the filter instead of removing it', async () => {
    const { settle, element } = await open('/jobs?status=running');
    backend.expectOne(listRequest(null)).flush(page(['j1', 'j2'], null));
    await settle();

    TestBed.inject(JobsStore).applyUpdates([updateFixture('j1', 'retrying', 1)]);
    await settle();

    const rows = element().querySelectorAll('tf-job-row');
    expect(rows).toHaveLength(2);
    expect(rows[0]?.classList.contains('tf-job-row--muted')).toBe(true);
    expect(rows[1]?.classList.contains('tf-job-row--muted')).toBe(false);
  });

  it('counts rows that left the filter and refreshes the page on request', async () => {
    const { store, settle, element } = await open('/jobs?status=running');
    backend.expectOne(listRequest(null)).flush(page(['j1', 'j2', 'j3'], null));
    await settle();
    const stale = (): HTMLElement | null => element().querySelector('.tf-jobs__notice--stale');
    expect(stale()).toBeNull();

    TestBed.inject(JobsStore).applyUpdates([
      updateFixture('j1', 'retrying', 1),
      updateFixture('j3', 'retrying', 1),
    ]);
    await settle();
    expect(store.staleCount()).toBe(2);
    stale()?.querySelector('button')?.click();
    await afterDebounce();

    backend.expectOne(listRequest(null)).flush(page(['j2'], null));
    await settle();
    expect(store.staleCount()).toBe(0);
    expect(stale()).toBeNull();
  });

  it('offers no refresh for rows that finished, the page reloads for them anyway', async () => {
    const { store, settle } = await open('/jobs?status=running');
    backend.expectOne(listRequest(null)).flush(page(['j1', 'j2'], null));
    await settle();

    const finished = [updateFixture('j1', 'succeeded', 1)];
    TestBed.inject(JobsStore).applyUpdates(finished);
    events.updates$.next(finished);
    expect(store.staleCount()).toBe(0);

    await afterDebounce();
    backend.expectOne(listRequest(null)).flush(page(['j2'], null));
  });

  it('never counts rows as stale without a status filter', async () => {
    const { store, settle } = await open('/jobs');
    backend.expectOne(listRequest(null)).flush(page(['j1'], null));
    await settle();

    TestBed.inject(JobsStore).applyUpdates([updateFixture('j1', 'retrying', 1)]);
    expect(store.staleCount()).toBe(0);
  });

  describe('when the tab becomes visible again', () => {
    async function openWithFakeTimers(url: string, after: string | null) {
      const opened = await open(url);
      backend.expectOne(listRequest(after)).flush(page(['j1'], null));
      await opened.settle();
      vi.useFakeTimers();
      return opened;
    }

    afterEach(() => {
      vi.useRealTimers();
    });

    it('reloads the first page after a long absence', async () => {
      await openWithFakeTimers('/jobs?status=running', null);

      visible$.next(false);
      vi.advanceTimersByTime(RELOAD_AFTER_HIDDEN_MS);
      visible$.next(true);
      vi.advanceTimersByTime(RELOAD_DEBOUNCE_MS);

      backend.expectOne(listRequest(null)).flush(page(['j2'], null));
    });

    it('keeps the first page after a short absence, the live stream kept it fresh', async () => {
      await openWithFakeTimers('/jobs?status=running', null);

      visible$.next(false);
      vi.advanceTimersByTime(RELOAD_AFTER_HIDDEN_MS - 1);
      visible$.next(true);
      vi.advanceTimersByTime(RELOAD_DEBOUNCE_MS);

      backend.expectNone(listRequest(null));
    });

    it('keeps later pages in place even after a long absence', async () => {
      await openWithFakeTimers('/jobs?status=running&after=j5', 'j5');

      visible$.next(false);
      vi.advanceTimersByTime(RELOAD_AFTER_HIDDEN_MS);
      visible$.next(true);
      vi.advanceTimersByTime(RELOAD_DEBOUNCE_MS);

      backend.expectNone(listRequest('j5'));
    });
  });

  it('keeps the list and offers a retry when loading fails', async () => {
    const { store, settle, element } = await open('/jobs');
    backend
      .expectOne(listRequest(null))
      .flush(null, { status: 503, statusText: 'Service Unavailable' });
    await settle();

    expect(store.error()).not.toBeNull();
    expect(notifier.error).not.toHaveBeenCalled();
    expect(
      element().querySelector('.tf-jobs__problem .tf-error-text__message')?.textContent.trim(),
    ).toBe(API_ERROR_MESSAGES.unavailable);
    element().querySelector<HTMLButtonElement>('[role="status"] button')?.click();
    await afterDebounce();

    backend.expectOne(listRequest(null)).flush(page(['j1'], null));
  });
});
