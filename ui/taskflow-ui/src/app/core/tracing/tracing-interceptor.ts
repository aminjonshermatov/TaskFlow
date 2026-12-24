import { HttpErrorResponse, type HttpInterceptorFn, HttpResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { ApiError } from '@core/http/api-error';
import { NO_TRACE } from '@core/http/request-options';
import { defer, finalize, tap } from 'rxjs';
import { BrowserTracing } from './browser-tracing';
import type { RequestResult } from './request-tracer';

export const tracingInterceptor: HttpInterceptorFn = (request, next) => {
  const tracer = request.context.get(NO_TRACE) ? null : inject(BrowserTracing).tracer;
  if (tracer === null) {
    return next(request);
  }
  return defer(() => {
    const span = tracer.start(request.method, request.url);
    if (span === null) {
      return next(request);
    }
    let result: RequestResult = { kind: 'canceled' };
    return next(request.clone({ setHeaders: span.headers })).pipe(
      tap({
        next: (event) => {
          if (event instanceof HttpResponse) {
            result = { kind: 'response', status: event.status };
          }
        },
        error: (error: unknown) => {
          result = failure(error);
        },
      }),
      finalize(() => {
        span.end(result);
      }),
    );
  });
};

function failure(error: unknown): RequestResult {
  if (error instanceof ApiError || error instanceof HttpErrorResponse) {
    return {
      kind: 'error',
      status: error.status,
      errorType: error.status > 0 ? String(error.status) : 'network',
    };
  }
  return { kind: 'error', status: 0, errorType: error instanceof Error ? error.name : 'unknown' };
}
