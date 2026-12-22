import { HttpClient, HttpHeaders, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { type Observable, throwError } from 'rxjs';
import { APP_CONFIG, type AppConfig } from '@core/config/app-config';
import { Notifier } from '@core/notifications/notifier';
import { API_ERROR_MESSAGES, ApiError } from './api-error';
import {
  IDEMPOTENCY_KEY_HEADER,
  TASKFLOW_INTERCEPTORS,
  errorInterceptor,
  parseRetryAfterMs,
} from './interceptors';
import { LoadingIndicator } from './loading-indicator';
import { requestContext } from './request-options';

const RETRY_DELAYS = [100, 200];
const UNAVAILABLE = { status: 503, statusText: 'Service Unavailable' };

describe('HTTP interceptors', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let notifier: { error: ReturnType<typeof vi.fn> };
  let loading: LoadingIndicator;

  beforeEach(() => {
    vi.useFakeTimers();
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
    notifier = { error: vi.fn() };
    const config: AppConfig = {
      apiBaseUrl: '',
      httpRetryDelaysMs: RETRY_DELAYS,
      workersPollIntervalMs: 5_000,
    };
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([...TASKFLOW_INTERCEPTORS])),
        provideHttpClientTesting(),
        { provide: APP_CONFIG, useValue: config },
        { provide: Notifier, useValue: notifier },
      ],
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
    loading = TestBed.inject(LoadingIndicator);
  });

  afterEach(() => {
    backend.verify();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  function capture(request: Observable<unknown>) {
    const result: { value?: unknown; error?: unknown } = {};
    request.subscribe({
      next: (value) => (result.value = value),
      error: (error: unknown) => (result.error = error),
    });
    return result;
  }

  describe('retry', () => {
    it('retries a GET after a jittered backoff and succeeds', () => {
      const result = capture(http.get('/api/jobs'));

      backend.expectOne('/api/jobs').flush(null, UNAVAILABLE);
      vi.advanceTimersByTime(74);
      backend.expectNone('/api/jobs');
      vi.advanceTimersByTime(1);
      backend.expectOne('/api/jobs').flush({ items: [] });

      expect(result.value).toEqual({ items: [] });
      expect(notifier.error).not.toHaveBeenCalled();
    });

    it('waits for Retry-After instead of the backoff', () => {
      capture(http.get('/api/workers'));

      backend
        .expectOne('/api/workers')
        .flush(null, { ...UNAVAILABLE, headers: new HttpHeaders({ 'Retry-After': '1' }) });
      vi.advanceTimersByTime(999);
      backend.expectNone('/api/workers');
      vi.advanceTimersByTime(1);
      backend.expectOne('/api/workers').flush([]);
    });

    it('retries network errors', () => {
      const result = capture(http.get('/api/jobs'));

      backend.expectOne('/api/jobs').error(new ProgressEvent('error'));
      vi.advanceTimersByTime(75);
      backend.expectOne('/api/jobs').flush({ items: [] });

      expect(result.error).toBeUndefined();
    });

    it('gives up after the configured retries with one ApiError and one notification', () => {
      const result = capture(http.get('/api/jobs'));

      for (const delay of [0, ...RETRY_DELAYS.map((base) => base * 0.75)]) {
        vi.advanceTimersByTime(delay);
        backend.expectOne('/api/jobs').flush(null, UNAVAILABLE);
      }

      expect(result.error).toBeInstanceOf(ApiError);
      expect((result.error as ApiError).status).toBe(503);
      expect(notifier.error).toHaveBeenCalledOnce();
    });

    it('never retries a POST without an Idempotency-Key', () => {
      const result = capture(http.post('/api/jobs', { command: 'echo hi' }));

      backend.expectOne('/api/jobs').flush(null, UNAVAILABLE);
      vi.advanceTimersByTime(10_000);

      expect(result.error).toBeInstanceOf(ApiError);
    });

    it('retries a POST that carries an Idempotency-Key', () => {
      capture(
        http.post(
          '/api/jobs',
          { command: 'echo hi' },
          { headers: { [IDEMPOTENCY_KEY_HEADER]: 'key-1' } },
        ),
      );

      backend.expectOne('/api/jobs').flush(null, UNAVAILABLE);
      vi.advanceTimersByTime(75);
      const retried = backend.expectOne('/api/jobs');
      expect(retried.request.headers.get(IDEMPOTENCY_KEY_HEADER)).toBe('key-1');
      retried.flush({});
    });

    it('retries POST …/cancel, but not other POSTs on a job', () => {
      capture(http.post('/api/jobs/0194/cancel', null));
      backend.expectOne('/api/jobs/0194/cancel').flush(null, UNAVAILABLE);
      vi.advanceTimersByTime(75);
      backend
        .expectOne('/api/jobs/0194/cancel')
        .flush(null, { status: 202, statusText: 'Accepted' });

      const other = capture(http.post('/api/jobs/0194/other', null));
      backend.expectOne('/api/jobs/0194/other').flush(null, UNAVAILABLE);
      vi.advanceTimersByTime(10_000);
      expect(other.error).toBeInstanceOf(ApiError);
    });

    it('does not retry errors that are not transient', () => {
      const result = capture(http.get('/api/jobs/missing'));

      backend
        .expectOne('/api/jobs/missing')
        .flush({ title: 'Not Found', status: 404 }, { status: 404, statusText: 'Not Found' });
      vi.advanceTimersByTime(10_000);

      expect((result.error as ApiError).status).toBe(404);
    });

    it('respects NO_RETRY', () => {
      const result = capture(http.get('/api/jobs', { context: requestContext({ noRetry: true }) }));

      backend.expectOne('/api/jobs').flush(null, UNAVAILABLE);
      vi.advanceTimersByTime(10_000);

      expect(result.error).toBeInstanceOf(ApiError);
    });
  });

  describe('errors', () => {
    it('passes errors that are not HTTP responses through unchanged', () => {
      const failure = new Error('serialization failed');
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        providers: [
          provideHttpClient(withInterceptors([errorInterceptor, () => throwError(() => failure)])),
          provideHttpClientTesting(),
          { provide: Notifier, useValue: notifier },
        ],
      });

      const result = capture(TestBed.inject(HttpClient).get('/api/jobs'));

      expect(result.error).toBe(failure);
      expect(notifier.error).not.toHaveBeenCalled();
      backend = TestBed.inject(HttpTestingController);
    });

    it('leaves validation errors to the form', () => {
      const result = capture(http.post('/api/jobs', {}));

      backend
        .expectOne('/api/jobs')
        .flush(
          { status: 400, errors: { Command: ['Command must not be empty.'] } },
          { status: 400, statusText: 'Bad Request' },
        );

      expect((result.error as ApiError).kind).toBe('validation');
      expect(notifier.error).not.toHaveBeenCalled();
    });

    it('notifies in its own words and keeps the API text as the detail', () => {
      capture(http.get('/api/jobs/0194'));

      backend
        .expectOne('/api/jobs/0194')
        .flush(
          { title: 'Not Found', detail: 'Job 0194 was not found.', status: 404 },
          { status: 404, statusText: 'Not Found' },
        );

      expect(notifier.error).toHaveBeenCalledWith({
        message: API_ERROR_MESSAGES.notFound,
        detail: 'Job 0194 was not found.',
      });
    });

    it('respects NO_GLOBAL_ERROR', () => {
      const result = capture(
        http.post('/api/jobs/0194/cancel', null, {
          context: requestContext({ noGlobalError: true }),
        }),
      );

      backend
        .expectOne('/api/jobs/0194/cancel')
        .flush({ title: 'Conflict', status: 409 }, { status: 409, statusText: 'Conflict' });

      expect((result.error as ApiError).status).toBe(409);
      expect(notifier.error).not.toHaveBeenCalled();
    });
  });

  describe('loading', () => {
    it('stays active across retries and stops after the final answer', () => {
      capture(http.get('/api/jobs'));
      expect(loading.active()).toBe(true);

      backend.expectOne('/api/jobs').flush(null, UNAVAILABLE);
      expect(loading.active()).toBe(true);
      vi.advanceTimersByTime(75);
      backend.expectOne('/api/jobs').flush({ items: [] });

      expect(loading.active()).toBe(false);
    });

    it('ignores SILENT requests', () => {
      capture(http.get('/api/workers', { context: requestContext({ silent: true }) }));

      expect(loading.active()).toBe(false);
      backend.expectOne('/api/workers').flush([]);
    });

    it('stops when the caller unsubscribes', () => {
      const subscription = http.get('/api/jobs').subscribe();
      expect(loading.active()).toBe(true);

      subscription.unsubscribe();

      expect(loading.active()).toBe(false);
      expect(backend.expectOne('/api/jobs').cancelled).toBe(true);
    });
  });
});

describe('parseRetryAfterMs', () => {
  const now = Date.parse('2026-12-22T10:00:00Z');

  it.each([
    ['1', 1_000],
    ['0', 0],
    ['Tue, 22 Dec 2026 10:00:05 GMT', 5_000],
    ['Tue, 22 Dec 2026 09:59:00 GMT', 0],
  ])('reads %j as %d ms', (header, expected) => {
    expect(parseRetryAfterMs(header, now)).toBe(expected);
  });

  it.each([null, '', '-1', 'soon'])('ignores %j', (header) => {
    expect(parseRetryAfterMs(header, now)).toBeNull();
  });
});
