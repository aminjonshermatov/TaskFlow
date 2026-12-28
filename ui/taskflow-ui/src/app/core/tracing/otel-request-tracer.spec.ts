import { SpanKind, SpanStatusCode } from '@opentelemetry/api';
import { InMemorySpanExporter, SimpleSpanProcessor } from '@opentelemetry/sdk-trace-web';
import { UI_SERVICE_NAME, createOtelRequestTracer } from './otel-request-tracer';

const ORIGIN = 'http://localhost:8080';
const TRACEPARENT = /^00-([0-9a-f]{32})-([0-9a-f]{16})-(0[01])$/;

describe('createOtelRequestTracer', () => {
  let exporter: InMemorySpanExporter;

  beforeEach(() => {
    exporter = new InMemorySpanExporter();
  });

  function tracer(options: { apiBaseUrl?: string; sampleRatio?: number } = {}) {
    return createOtelRequestTracer({
      endpoint: '/otlp/v1/traces',
      sampleRatio: options.sampleRatio ?? 1,
      apiBaseUrl: options.apiBaseUrl ?? '',
      origin: ORIGIN,
      spanProcessor: new SimpleSpanProcessor(exporter),
    });
  }

  it('starts a client span named by the OpenAPI path template and passes it in traceparent', () => {
    const span = tracer().start('POST', '/api/jobs/0198a2b4-0000-7000-8000-000000000001/cancel');
    span?.end({ kind: 'response', status: 202 });

    const [exported] = exporter.getFinishedSpans();
    expect(exported?.name).toBe('POST /api/jobs/{jobId}/cancel');
    expect(exported?.kind).toBe(SpanKind.CLIENT);
    expect(exported?.parentSpanContext).toBeUndefined();
    expect(exported?.resource.attributes['service.name']).toBe(UI_SERVICE_NAME);
    expect(exported?.attributes).toEqual({
      'http.request.method': 'POST',
      'url.full': `${ORIGIN}/api/jobs/0198a2b4-0000-7000-8000-000000000001/cancel`,
      'url.template': '/api/jobs/{jobId}/cancel',
      'http.response.status_code': 202,
    });
    const [, traceId, spanId, flags] = TRACEPARENT.exec(span?.headers['traceparent'] ?? '') ?? [];
    expect(traceId).toBe(exported?.spanContext().traceId);
    expect(spanId).toBe(exported?.spanContext().spanId);
    expect(flags).toBe('01');
  });

  it('starts every request as a new root', () => {
    const subject = tracer();
    subject.start('GET', '/api/jobs')?.end({ kind: 'response', status: 200 });
    subject.start('GET', '/api/jobs')?.end({ kind: 'response', status: 200 });

    const [first, second] = exporter.getFinishedSpans();
    expect(first?.spanContext().traceId).not.toBe(second?.spanContext().traceId);
  });

  it.each([
    ['a path that is not an API operation', '/ru/assets/icons.svg'],
    ['another origin', 'https://cdn.example/api/jobs'],
    ['a protocol-relative URL', '//cdn.example/api/jobs'],
  ])('does not trace %s', (_, url) => {
    expect(tracer().start('GET', url)).toBeNull();
  });

  it.each([
    [
      'POST',
      '/api/jobs/0198a2b4-0000-7000-8000-000000000001/retry',
      'POST /api/jobs/{jobId}/retry',
    ],
    ['GET', '/api/runs', 'GET /api/runs'],
    ['GET', '/api/runs/0198a2b4-0000-7000-8000-000000000002', 'GET /api/runs/{runId}'],
    [
      'POST',
      '/api/runs/0198a2b4-0000-7000-8000-000000000002/cancel',
      'POST /api/runs/{runId}/cancel',
    ],
  ])('names %s %s by its template', (method, url, name) => {
    tracer().start(method, url)?.end({ kind: 'response', status: 200 });

    expect(exporter.getFinishedSpans()[0]?.name).toBe(name);
  });

  it('traces an absolute URL of its own origin', () => {
    expect(tracer().start('GET', `${ORIGIN}/api/workers`)).not.toBeNull();
  });

  it('matches the path without the query string', () => {
    tracer().start('GET', '/api/jobs?status=failed')?.end({ kind: 'response', status: 200 });

    expect(exporter.getFinishedSpans()[0]?.name).toBe('GET /api/jobs');
  });

  it('traces only requests under the configured API origin', () => {
    const subject = tracer({ apiBaseUrl: 'https://api.example' });

    expect(subject.start('GET', 'https://api.example/api/jobs')).not.toBeNull();
    expect(subject.start('GET', '/api/jobs')).toBeNull();
    expect(subject.start('GET', 'https://api.example.evil/api/jobs')).toBeNull();
  });

  it('marks a failed request as an error with its status', () => {
    tracer().start('POST', '/api/jobs')?.end({ kind: 'error', status: 503, errorType: '503' });

    const [exported] = exporter.getFinishedSpans();
    expect(exported?.status.code).toBe(SpanStatusCode.ERROR);
    expect(exported?.attributes['http.response.status_code']).toBe(503);
    expect(exported?.attributes['error.type']).toBe('503');
  });

  it('marks a network failure as an error without a status code', () => {
    tracer().start('GET', '/api/jobs')?.end({ kind: 'error', status: 0, errorType: 'network' });

    const [exported] = exporter.getFinishedSpans();
    expect(exported?.status.code).toBe(SpanStatusCode.ERROR);
    expect(exported?.attributes['http.response.status_code']).toBeUndefined();
    expect(exported?.attributes['error.type']).toBe('network');
  });

  it('records a canceled request as an event, not as an error', () => {
    tracer().start('GET', '/api/jobs')?.end({ kind: 'canceled' });

    const [exported] = exporter.getFinishedSpans();
    expect(exported?.status.code).toBe(SpanStatusCode.UNSET);
    expect(exported?.events.map((event) => event.name)).toEqual(['canceled']);
  });

  it('propagates the decision not to sample, so the coordinator drops the trace too', () => {
    const span = tracer({ sampleRatio: 0 }).start('GET', '/api/jobs');
    span?.end({ kind: 'response', status: 200 });

    expect(TRACEPARENT.exec(span?.headers['traceparent'] ?? '')?.[3]).toBe('00');
    expect(exporter.getFinishedSpans()).toEqual([]);
  });
});
