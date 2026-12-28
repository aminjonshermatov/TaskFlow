import {
  ROOT_CONTEXT,
  type Span,
  SpanKind,
  SpanStatusCode,
  type Tracer,
  defaultTextMapSetter,
  trace,
} from '@opentelemetry/api';
import { W3CTraceContextPropagator } from '@opentelemetry/core';
import { OTLPTraceExporter } from '@opentelemetry/exporter-trace-otlp-http';
import { resourceFromAttributes } from '@opentelemetry/resources';
import {
  BatchSpanProcessor,
  type SpanProcessor,
  TraceIdRatioBasedSampler,
  WebTracerProvider,
} from '@opentelemetry/sdk-trace-web';
import { pathPattern } from '@core/api/api-paths';
import { cancelJob } from '@core/api/generated/fn/jobs/cancel-job';
import { getJob } from '@core/api/generated/fn/jobs/get-job';
import { getJobLogs } from '@core/api/generated/fn/jobs/get-job-logs';
import { listJobs } from '@core/api/generated/fn/jobs/list-jobs';
import { retryJob } from '@core/api/generated/fn/jobs/retry-job';
import { submitJob } from '@core/api/generated/fn/jobs/submit-job';
import { cancelRun } from '@core/api/generated/fn/runs/cancel-run';
import { getRun } from '@core/api/generated/fn/runs/get-run';
import { listRuns } from '@core/api/generated/fn/runs/list-runs';
import { listWorkers } from '@core/api/generated/fn/workers/list-workers';
import type { RequestResult, RequestSpan, RequestTracer } from './request-tracer';

export const UI_SERVICE_NAME = 'taskflow-ui';

const API_PATHS: readonly string[] = [
  listJobs.PATH,
  submitJob.PATH,
  getJob.PATH,
  cancelJob.PATH,
  retryJob.PATH,
  getJobLogs.PATH,
  listRuns.PATH,
  getRun.PATH,
  cancelRun.PATH,
  listWorkers.PATH,
];

export interface OtelRequestTracerOptions {
  readonly endpoint: string;
  readonly sampleRatio: number;
  readonly apiBaseUrl: string;
  readonly origin: string;
  readonly spanProcessor?: SpanProcessor;
}

interface ApiRoute {
  readonly template: string;
  readonly pattern: RegExp;
}

export function createOtelRequestTracer(options: OtelRequestTracerOptions): RequestTracer {
  const provider = new WebTracerProvider({
    resource: resourceFromAttributes({ 'service.name': UI_SERVICE_NAME }),
    sampler: new TraceIdRatioBasedSampler(options.sampleRatio),
    spanProcessors: [
      options.spanProcessor ??
        new BatchSpanProcessor(new OTLPTraceExporter({ url: options.endpoint })),
    ],
  });
  return new OtelRequestTracer(
    provider.getTracer(UI_SERVICE_NAME),
    options.apiBaseUrl,
    options.origin,
  );
}

class OtelRequestTracer implements RequestTracer {
  private readonly propagator = new W3CTraceContextPropagator();
  private readonly routes: readonly ApiRoute[] = API_PATHS.map((template) => ({
    template,
    pattern: new RegExp(`^${pathPattern(template).source}`),
  }));

  constructor(
    private readonly tracer: Tracer,
    private readonly apiBaseUrl: string,
    private readonly origin: string,
  ) {}

  start(method: string, url: string): RequestSpan | null {
    const path = this.apiPath(url);
    const template =
      path === null ? undefined : this.routes.find((route) => route.pattern.test(path))?.template;
    if (template === undefined) {
      return null;
    }
    const span = this.tracer.startSpan(
      `${method} ${template}`,
      {
        kind: SpanKind.CLIENT,
        attributes: {
          'http.request.method': method,
          'url.full': new URL(url, this.origin).href,
          'url.template': template,
        },
      },
      ROOT_CONTEXT,
    );
    const headers: Record<string, string> = {};
    this.propagator.inject(trace.setSpan(ROOT_CONTEXT, span), headers, defaultTextMapSetter);
    return {
      headers,
      end: (result) => {
        endSpan(span, result);
      },
    };
  }

  private apiPath(url: string): string | null {
    const path = url.split(/[?#]/, 1)[0] ?? '';
    if (this.apiBaseUrl !== '') {
      return path.startsWith(`${this.apiBaseUrl}/`) ? path.slice(this.apiBaseUrl.length) : null;
    }
    if (path.startsWith('/') && !path.startsWith('//')) {
      return path;
    }
    const absolute = URL.parse(path);
    return absolute?.origin === this.origin ? absolute.pathname : null;
  }
}

function endSpan(span: Span, result: RequestResult): void {
  switch (result.kind) {
    case 'response':
      span.setAttribute('http.response.status_code', result.status);
      break;
    case 'error':
      if (result.status > 0) {
        span.setAttribute('http.response.status_code', result.status);
      }
      span.setAttribute('error.type', result.errorType);
      span.setStatus({ code: SpanStatusCode.ERROR });
      break;
    case 'canceled':
      span.addEvent('canceled');
      break;
  }
  span.end();
}
