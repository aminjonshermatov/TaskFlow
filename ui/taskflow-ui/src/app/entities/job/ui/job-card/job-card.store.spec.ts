import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideApi } from '@core/api/provide-api';
import { APP_CONFIG } from '@core/config/app-config';
import { TASKFLOW_INTERCEPTORS } from '@core/http/interceptors';
import { Notifier } from '@core/notifications/notifier';
import { Subject } from 'rxjs';
import { JobEvents } from '../../data/job-events';
import { JobsStore } from '../../data/jobs.store';
import type { JobUpdate } from '../../model/job';
import type { JobAttempt } from '../../model/job-attempt';
import { jobFixture, updateFixture } from '../../testing/job-fixtures';
import { ATTEMPTS_REFRESH_MS, JobCardStore, PAUSE_ANSWER_MS } from './job-card.store';

const A = '0194f3a2-0000-7000-8000-00000000000a';
const B = '0194f3a2-0000-7000-8000-00000000000b';

function attempt(overrides: Partial<JobAttempt> = {}): JobAttempt {
  return {
    attempt: 1,
    workerId: 'worker-1',
    result: null,
    exitCode: null,
    error: null,
    startedAt: '2026-12-22T10:00:01Z',
    finishedAt: null,
    memoryMiB: null,
    cpuMillis: null,
    terminalOpenedAt: null,
    pausedAt: null,
    pausedUntil: null,
    sandboxHeldUntil: null,
    sandboxReleasedAt: null,
    sandboxHoldRefused: false,
    ...overrides,
  };
}

describe('JobCardStore', () => {
  let backend: HttpTestingController;
  let events: { updates$: Subject<readonly JobUpdate[]>; opened$: Subject<void> };
  let store: InstanceType<typeof JobCardStore>;
  let jobs: InstanceType<typeof JobsStore>;

  let notify: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    notify = vi.fn();
    vi.useFakeTimers();
    events = { updates$: new Subject(), opened$: new Subject() };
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
        { provide: Notifier, useValue: { error: notify } },
        JobCardStore,
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    store = TestBed.inject(JobCardStore);
    jobs = TestBed.inject(JobsStore);
  });

  afterEach(() => {
    backend.verify();
    vi.useRealTimers();
  });

  const jobRequest = (id: string) => backend.expectOne(`/api/jobs/${id}`);

  function showLoaded(id: string, attempts: JobAttempt[] = [attempt()]): void {
    store.show(id);
    jobRequest(id).flush({ ...jobFixture({ id, status: 'running' }), attempts });
  }

  it('loads the job into the shared cache and keeps attempts in the card', () => {
    showLoaded(A);

    expect(store.isLoaded()).toBe(true);
    expect(jobs.byId(A)?.status).toBe('running');
    expect(jobs.byId(A)).not.toHaveProperty('attempts');
    expect(store.attempts()).toEqual([attempt()]);
  });

  it('shows "not found" for a 404 and stops there', () => {
    store.show(A);
    jobRequest(A).flush(null, { status: 404, statusText: 'Not Found' });

    expect(store.notFound()).toBe(true);
    events.opened$.next();
    backend.expectNone(`/api/jobs/${A}`);
  });

  it('refetches attempts on events for this job, at most once per interval', () => {
    showLoaded(A);

    events.updates$.next([updateFixture(B, 'running', 1)]);
    backend.expectNone(`/api/jobs/${A}`);

    events.updates$.next([updateFixture(A, 'running', 1)]);
    jobRequest(A).flush({ ...jobFixture({ id: A, status: 'running' }), attempts: [attempt()] });
    events.updates$.next([updateFixture(A, 'retrying', 1)]);
    events.updates$.next([updateFixture(A, 'queued', 2)]);
    backend.expectNone(`/api/jobs/${A}`);

    vi.advanceTimersByTime(ATTEMPTS_REFRESH_MS);
    jobRequest(A).flush({
      ...jobFixture({ id: A, status: 'queued', currentAttempt: 2 }),
      attempts: [attempt({ result: 'failed', exitCode: 1 }), attempt({ attempt: 2 })],
    });

    expect(store.attempts().map((item) => item.attempt)).toEqual([1, 2]);
  });

  it('refetches when the event stream reopens', () => {
    showLoaded(A);

    events.opened$.next();

    jobRequest(A).flush({ ...jobFixture({ id: A }), attempts: [] });
  });

  it('refetches once more when an event overtook the first load', () => {
    store.show(A);
    jobs.upsert([jobFixture({ id: A, status: 'running' })]);
    jobs.applyUpdates([updateFixture(A, 'succeeded', 1)]);

    jobRequest(A).flush({ ...jobFixture({ id: A, status: 'running' }), attempts: [attempt()] });

    jobRequest(A).flush({
      ...jobFixture({ id: A, status: 'succeeded' }),
      attempts: [attempt({ result: 'succeeded', exitCode: 0 })],
    });
    expect(store.attempts()[0]?.result).toBe('succeeded');
  });

  it('keeps unchanged attempt objects, so their rows do not re-render', () => {
    showLoaded(A, [attempt({ result: 'failed' }), attempt({ attempt: 2 })]);
    const [first] = store.attempts();

    events.updates$.next([updateFixture(A, 'succeeded', 2)]);
    jobRequest(A).flush({
      ...jobFixture({ id: A, status: 'succeeded', currentAttempt: 2 }),
      attempts: [attempt({ result: 'failed' }), attempt({ attempt: 2, result: 'succeeded' })],
    });

    expect(store.attempts()[0]).toBe(first);
    expect(store.attempts()[1]?.result).toBe('succeeded');
  });

  it('drops the old job when shown another one', () => {
    store.show(A);
    const stale = jobRequest(A);

    store.show(B);
    expect(stale.cancelled).toBe(true);
    jobRequest(B).flush({ ...jobFixture({ id: B }), attempts: [] });

    expect(store.jobId()).toBe(B);
    expect(store.attempts()).toEqual([]);
    events.updates$.next([updateFixture(A, 'running', 1)]);
    backend.expectNone(`/api/jobs/${A}`);
  });

  it('keeps the loaded job on screen until the next one arrives, then switches at once', () => {
    showLoaded(A);

    store.show(B);
    expect(store.jobId()).toBe(A);
    expect(store.switching()).toBe(true);
    expect(store.attempts()).toHaveLength(1);
    expect(store.canCancel()).toBe(false);

    jobRequest(B).flush({
      ...jobFixture({ id: B, status: 'running' }),
      description: 'next',
      attempts: [attempt({ workerId: 'worker-2' })],
    });

    expect(store.jobId()).toBe(B);
    expect(store.switching()).toBe(false);
    expect(store.description()).toBe('next');
    expect(store.attempts()[0]?.workerId).toBe('worker-2');
    expect(store.canCancel()).toBe(true);
  });

  it('switches to "not found" when the next job does not exist', () => {
    showLoaded(A);

    store.show(B);
    jobRequest(B).flush(
      { title: 'Not found', status: 404 },
      { status: 404, statusText: 'Not Found' },
    );

    expect(store.jobId()).toBe(B);
    expect(store.notFound()).toBe(true);
    expect(store.switching()).toBe(false);
  });

  it('stays on the current job when the user comes back before the next one loaded', () => {
    showLoaded(A);

    store.show(B);
    const next = jobRequest(B);
    store.show(A);

    expect(next.cancelled).toBe(true);
    expect(store.switching()).toBe(false);
    jobRequest(A).flush({ ...jobFixture({ id: A, status: 'running' }), attempts: [attempt()] });
    expect(store.jobId()).toBe(A);
    expect(store.attempts()).toHaveLength(1);
  });

  it('shows "cancel requested" after 202 until the status arrives', () => {
    showLoaded(A);

    store.cancel();
    backend.expectOne({ method: 'POST', url: `/api/jobs/${A}/cancel` }).flush(null, {
      status: 202,
      statusText: 'Accepted',
    });

    expect(store.cancelPending()).toBe(true);
    expect(store.canCancel()).toBe(false);
    jobs.applyUpdates([updateFixture(A, 'canceled', 1)]);
    expect(store.cancelPending()).toBe(false);
    expect(store.isTerminal()).toBe(true);
  });

  it('explains a 409 and refetches the finished job', () => {
    showLoaded(A);

    store.cancel();
    backend
      .expectOne({ method: 'POST', url: `/api/jobs/${A}/cancel` })
      .flush(
        { title: 'Job is already finished.', status: 409 },
        { status: 409, statusText: 'Conflict' },
      );

    expect(store.cancelState()).toBe('too-late');
    jobRequest(A).flush({ ...jobFixture({ id: A, status: 'succeeded' }), attempts: [] });
    expect(store.isTerminal()).toBe(true);
  });

  it('sends a cancel for the next job while the previous one is still in flight', () => {
    showLoaded(A);
    store.cancel();
    const cancelA = backend.expectOne({ method: 'POST', url: `/api/jobs/${A}/cancel` });

    showLoaded(B);
    store.cancel();
    const cancelB = backend.expectOne({ method: 'POST', url: `/api/jobs/${B}/cancel` });
    expect(cancelA.cancelled).toBe(false);
    expect(store.cancelState()).toBe('requesting');

    cancelA.flush(null, { status: 202, statusText: 'Accepted' });
    expect(store.cancelState()).toBe('requesting');
    cancelB.flush(null, { status: 202, statusText: 'Accepted' });
    expect(store.cancelState()).toBe('requested');
  });

  it('sends one cancel on a double click', () => {
    showLoaded(A);

    store.cancel();
    store.cancel();

    backend
      .expectOne({ method: 'POST', url: `/api/jobs/${A}/cancel` })
      .flush(null, { status: 202, statusText: 'Accepted' });
  });

  describe('pause', () => {
    const until = '2026-12-31T10:30:00Z';

    function changed(pausedUntil: string | null): void {
      events.updates$.next([updateFixture(A, 'running', 1)]);
      jobRequest(A).flush({
        ...jobFixture({ id: A, status: 'running' }),
        attempts: [attempt({ pausedUntil })],
      });
    }

    it('stays pending until the worker reports the change, and sends one request', () => {
      showLoaded(A);
      expect(store.pausable()).toBe(true);

      store.pause();
      store.pause();
      backend
        .expectOne(`/api/jobs/${A}/pause`)
        .flush(null, { status: 202, statusText: 'Accepted' });
      expect(store.pausePending()).toBe(true);

      changed(until);
      expect(store.pausedUntil()).toBe(until);
      expect([store.pausePending(), store.pausable()]).toEqual([false, false]);

      store.resume();
      backend
        .expectOne(`/api/jobs/${A}/resume`)
        .flush(null, { status: 202, statusText: 'Accepted' });
      expect(store.pausePending()).toBe(true);
      vi.advanceTimersByTime(ATTEMPTS_REFRESH_MS);
      changed(null);
      expect([store.pausePending(), store.pausable()]).toEqual([false, true]);
    });

    it('offers the button again when no worker answers', () => {
      showLoaded(A);
      store.pause();
      backend
        .expectOne(`/api/jobs/${A}/pause`)
        .flush(null, { status: 202, statusText: 'Accepted' });

      vi.advanceTimersByTime(PAUSE_ANSWER_MS);

      expect(store.pausePending()).toBe(false);
    });

    it('explains a refusal, refetches, and shows its own error for other failures', () => {
      showLoaded(A);
      store.pause();
      backend
        .expectOne(`/api/jobs/${A}/pause`)
        .flush(null, { status: 409, statusText: 'Conflict' });
      expect(store.pauseRefused()).toBe(true);
      jobRequest(A).flush({ ...jobFixture({ id: A, status: 'running' }), attempts: [attempt()] });

      store.pause();
      backend.expectOne(`/api/jobs/${A}/pause`).flush(null, { status: 500, statusText: 'Error' });
      expect(store.pauseRefused()).toBe(false);
      expect(store.pauseError()).not.toBeNull();
      expect(notify).not.toHaveBeenCalled();
    });

    it('is over with the attempt', () => {
      showLoaded(A, [attempt({ pausedUntil: until })]);
      jobs.applyUpdates([updateFixture(A, 'canceled', 1)]);

      expect(store.pausedUntil()).toBeNull();
    });
  });

  describe('kept sandbox', () => {
    const until = '2026-12-31T10:15:00Z';
    const held = attempt({ result: 'failed', sandboxHeldUntil: until });

    beforeEach(() => {
      vi.setSystemTime(new Date('2026-12-31T10:00:00Z'));
    });

    function showHeld(): void {
      store.show(A);
      jobRequest(A).flush({
        ...jobFixture({ id: A, status: 'failed' }),
        terminalEnabled: true,
        attempts: [held],
      });
    }

    it('offers the terminal of a finished job until the sandbox expires', () => {
      showHeld();
      expect(store.heldUntil()).toBe(until);
      expect(store.terminalAvailable()).toBe(true);

      vi.advanceTimersByTime(15 * 60_000 + 1_000);

      expect(store.heldUntil()).toBeNull();
      expect(store.terminalAvailable()).toBe(false);
    });

    it('releases once on a double click and follows the event', () => {
      showHeld();

      store.releaseSandbox();
      store.releaseSandbox();
      backend.expectOne(`/api/jobs/${A}/release-sandbox`).flush(null, {
        status: 202,
        statusText: 'Accepted',
      });
      expect(store.releasePending()).toBe(true);

      events.updates$.next([updateFixture(A, 'failed', 1)]);
      jobRequest(A).flush({
        ...jobFixture({ id: A, status: 'failed' }),
        terminalEnabled: true,
        attempts: [{ ...held, sandboxReleasedAt: '2026-12-31T10:00:01Z' }],
      });

      expect(store.heldUntil()).toBeNull();
      expect(store.terminalAvailable()).toBe(false);
    });

    it('refetches when the sandbox is already gone and shows its own error otherwise', () => {
      showHeld();

      store.releaseSandbox();
      backend
        .expectOne(`/api/jobs/${A}/release-sandbox`)
        .flush(null, { status: 500, statusText: 'Server Error' });
      expect(store.releaseError()).not.toBeNull();
      expect(notify).not.toHaveBeenCalled();

      store.releaseSandbox();
      backend
        .expectOne(`/api/jobs/${A}/release-sandbox`)
        .flush(null, { status: 409, statusText: 'Conflict' });
      expect(store.releaseError()).toBeNull();
      jobRequest(A).flush({ ...jobFixture({ id: A, status: 'failed' }), attempts: [held] });
    });

    it('says when the worker could not keep the sandbox', () => {
      store.show(A);
      jobRequest(A).flush({
        ...jobFixture({ id: A, status: 'failed' }),
        attempts: [attempt({ result: 'failed', sandboxHoldRefused: true })],
      });

      expect(store.holdRefused()).toBe(true);
      expect(store.heldUntil()).toBeNull();
    });
  });

  describe('retry', () => {
    const retryUrl = { method: 'POST', url: `/api/jobs/${A}/retry` };

    function showFailed(overrides: Parameters<typeof jobFixture>[0] = {}): void {
      store.show(A);
      jobRequest(A).flush({
        ...jobFixture({ id: A, status: 'failed', currentAttempt: 2, ...overrides }),
        attempts: [],
      });
    }

    it('offers a retry only for failed, timed out and lost jobs', () => {
      showLoaded(A);
      expect(store.retryVisible()).toBe(false);

      jobs.applyUpdates([updateFixture(A, 'timed_out', 1)]);
      expect(store.retryVisible()).toBe(true);
      expect(store.canRetry()).toBe(true);
    });

    it('asks for the current attempt and stays pending until the job reopens', () => {
      showFailed({ runId: 'run-1' });

      store.retryJob('all');
      const request = backend.expectOne(retryUrl);
      expect(request.request.body).toEqual({ attempt: 2, downstream: 'all' });
      request.flush(null, { status: 202, statusText: 'Accepted' });

      expect(store.retryPending()).toBe(true);
      expect(store.canRetry()).toBe(false);
      jobs.applyUpdates([updateFixture(A, 'retrying', 2, 1)]);
      expect(store.retryPending()).toBe(false);
      expect(store.retryVisible()).toBe(false);

      jobs.applyUpdates([updateFixture(A, 'failed', 3, 1)]);
      expect(store.canRetry()).toBe(true);
      vi.advanceTimersByTime(ATTEMPTS_REFRESH_MS);
      backend.match(`/api/jobs/${A}`);
    });

    it('sends no downstream for a job outside a run and one request on a double click', () => {
      showFailed();

      store.retryJob(null);
      store.retryJob(null);

      const request = backend.expectOne(retryUrl);
      expect(request.request.body).toEqual({ attempt: 2, downstream: null });
      request.flush(null, { status: 202, statusText: 'Accepted' });
    });

    it('explains a 409, refetches and lets the user try again', () => {
      showFailed();

      store.retryJob(null);
      backend
        .expectOne(retryUrl)
        .flush({ title: 'Conflict', status: 409 }, { status: 409, statusText: 'Conflict' });

      expect(store.retryConflict()).toBe(true);
      expect(store.canRetry()).toBe(true);
      jobRequest(A).flush({
        ...jobFixture({ id: A, status: 'failed', currentAttempt: 2 }),
        attempts: [],
      });
      expect(store.retryVisible()).toBe(true);
    });

    it('shows its own error for other failures', () => {
      const notify = vi.spyOn(TestBed.inject(Notifier), 'error');
      showFailed();

      store.retryJob(null);
      backend.expectOne(retryUrl).flush(null, { status: 500, statusText: 'Server Error' });

      expect(store.retryError()).not.toBeNull();
      expect(store.retryState()).toBe('idle');
      expect(notify).not.toHaveBeenCalled();
    });
  });
});
