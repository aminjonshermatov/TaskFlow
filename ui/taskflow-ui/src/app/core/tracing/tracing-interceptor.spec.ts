import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { APP_CONFIG, type AppConfig } from '@core/config/app-config';
import { TASKFLOW_INTERCEPTORS } from '@core/http/interceptors';
import { BACKGROUND_REQUEST } from '@core/http/request-options';
import { Notifier } from '@core/notifications/notifier';
import { BrowserTracing } from './browser-tracing';
import type { RequestResult, RequestSpan, RequestTracer } from './request-tracer';

const TRACEPARENT = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01';
const UNAVAILABLE = { status: 503, statusText: 'Service Unavailable' };

class FakeTracer implements RequestTracer {
  readonly started: string[] = [];
  readonly results: RequestResult[] = [];

  start(method: string, url: string): RequestSpan | null {
    if (!url.startsWith('/api/')) {
      return null;
    }
    this.started.push(`${method} ${url}`);
    return {
      headers: { traceparent: TRACEPARENT },
      end: (result) => {
        this.results.push(result);
      },
    };
  }
}

describe('tracingInterceptor', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let tracer: FakeTracer;
  let loaded: RequestTracer | null;

  beforeEach(() => {
    vi.useFakeTimers();
    vi.spyOn(Math, 'random').mockReturnValue(0.5);
    tracer = new FakeTracer();
    loaded = tracer;
    const config: AppConfig = {
      apiBaseUrl: '',
      httpRetryDelaysMs: [100],
      workersPollIntervalMs: 5_000,
    };
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([...TASKFLOW_INTERCEPTORS])),
        provideHttpClientTesting(),
        { provide: APP_CONFIG, useValue: config },
        { provide: Notifier, useValue: { error: vi.fn() } },
        {
          provide: BrowserTracing,
          useValue: {
            get tracer() {
              return loaded;
            },
          },
        },
      ],
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    backend.verify();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('sends traceparent and ends the span with the response status', () => {
    http.post('/api/jobs', {}).subscribe();

    const request = backend.expectOne('/api/jobs');
    expect(request.request.headers.get('traceparent')).toBe(TRACEPARENT);
    expect(tracer.results).toEqual([]);
    request.flush({}, { status: 201, statusText: 'Created' });

    expect(tracer.started).toEqual(['POST /api/jobs']);
    expect(tracer.results).toEqual([{ kind: 'response', status: 201 }]);
  });

  it('keeps one span over the retries, each retry with the same traceparent', () => {
    http.get('/api/jobs').subscribe();

    backend.expectOne('/api/jobs').flush(null, UNAVAILABLE);
    vi.advanceTimersByTime(100);
    const retried = backend.expectOne('/api/jobs');
    expect(retried.request.headers.get('traceparent')).toBe(TRACEPARENT);
    retried.flush({ items: [] });

    expect(tracer.started).toHaveLength(1);
    expect(tracer.results).toEqual([{ kind: 'response', status: 200 }]);
  });

  it('ends the span as an error after the retries give up', () => {
    http.get('/api/jobs').subscribe({ error: () => undefined });

    backend.expectOne('/api/jobs').flush(null, UNAVAILABLE);
    vi.advanceTimersByTime(100);
    backend.expectOne('/api/jobs').flush(null, UNAVAILABLE);

    expect(tracer.results).toEqual([{ kind: 'error', status: 503, errorType: '503' }]);
  });

  it('ends the span of a request that failed on the network', () => {
    http.post('/api/jobs/1/cancel', {}).subscribe({ error: () => undefined });

    backend.expectOne('/api/jobs/1/cancel').error(new ProgressEvent('error'));
    vi.advanceTimersByTime(100);
    backend.expectOne('/api/jobs/1/cancel').error(new ProgressEvent('error'));

    expect(tracer.results).toEqual([{ kind: 'error', status: 0, errorType: 'network' }]);
  });

  it('ends the span of a request the caller unsubscribed from as canceled', () => {
    const subscription = http.get('/api/jobs').subscribe();
    const request = backend.expectOne('/api/jobs');

    subscription.unsubscribe();

    expect(request.cancelled).toBe(true);
    expect(tracer.results).toEqual([{ kind: 'canceled' }]);
  });

  it('does not trace background requests', () => {
    http.get('/api/workers', { context: BACKGROUND_REQUEST }).subscribe();

    const request = backend.expectOne('/api/workers');
    expect(request.request.headers.has('traceparent')).toBe(false);
    request.flush([]);
    expect(tracer.started).toEqual([]);
  });

  it('leaves requests the tracer does not recognize untouched', () => {
    http.get('/ru/assets/icons.svg', { responseType: 'text' }).subscribe();

    const request = backend.expectOne('/ru/assets/icons.svg');
    expect(request.request.headers.has('traceparent')).toBe(false);
    request.flush('<svg/>');
  });

  it('passes requests through while the tracing chunk is not loaded', () => {
    loaded = null;
    http.get('/api/jobs').subscribe();

    const request = backend.expectOne('/api/jobs');
    expect(request.request.headers.has('traceparent')).toBe(false);
    request.flush({ items: [] });
  });
});
