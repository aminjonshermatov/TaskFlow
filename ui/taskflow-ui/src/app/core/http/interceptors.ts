import {
  HttpErrorResponse,
  type HttpInterceptorFn,
  type HttpRequest,
  HttpStatusCode,
} from '@angular/common/http';
import { inject } from '@angular/core';
import { pathPattern } from '@core/api/api-paths';
import { cancelJob } from '@core/api/generated/fn/jobs/cancel-job';
import { APP_CONFIG } from '@core/config/app-config';
import { Notifier } from '@core/notifications/notifier';
import { tracingInterceptor } from '@core/tracing/tracing-interceptor';
import { catchError, defer, finalize, retry, throwError, timer } from 'rxjs';
import { ApiError } from './api-error';
import { LoadingIndicator } from './loading-indicator';
import { NO_GLOBAL_ERROR, NO_RETRY, SILENT } from './request-options';

export const IDEMPOTENCY_KEY_HEADER = 'Idempotency-Key';
export const MAX_RETRY_AFTER_MS = 30_000;

const SAFE_METHODS = new Set(['GET', 'HEAD', 'OPTIONS']);
const TRANSIENT_STATUSES = new Set<number>([
  0,
  HttpStatusCode.BadGateway,
  HttpStatusCode.ServiceUnavailable,
  HttpStatusCode.GatewayTimeout,
]);
const CANCEL_PATH = pathPattern(cancelJob.PATH);

export function isRetryable(request: HttpRequest<unknown>): boolean {
  if (SAFE_METHODS.has(request.method)) {
    return true;
  }
  if (request.method !== 'POST') {
    return false;
  }
  return request.headers.has(IDEMPOTENCY_KEY_HEADER) || CANCEL_PATH.test(request.url);
}

export function retryDelayMs(
  error: HttpErrorResponse,
  baseMs: number,
  random: () => number,
): number {
  const retryAfter = parseRetryAfterMs(error.headers.get('Retry-After'), Date.now());
  if (retryAfter !== null) {
    return Math.min(retryAfter, MAX_RETRY_AFTER_MS);
  }
  return Math.round(baseMs / 2 + (random() * baseMs) / 2);
}

export function parseRetryAfterMs(header: string | null, nowMs: number): number | null {
  if (header === null || header.trim() === '') {
    return null;
  }
  const seconds = Number(header);
  if (Number.isFinite(seconds)) {
    return seconds >= 0 ? seconds * 1_000 : null;
  }
  const date = Date.parse(header);
  return Number.isNaN(date) ? null : Math.max(0, date - nowMs);
}

export const loadingInterceptor: HttpInterceptorFn = (request, next) => {
  if (request.context.get(SILENT)) {
    return next(request);
  }
  const indicator = inject(LoadingIndicator);
  return defer(() => {
    indicator.begin();
    return next(request).pipe(
      finalize(() => {
        indicator.end();
      }),
    );
  });
};

export const errorInterceptor: HttpInterceptorFn = (request, next) => {
  const notifier = inject(Notifier);
  return next(request).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse)) {
        return throwError(() => error);
      }
      const apiError = ApiError.from(error);
      if (!request.context.get(NO_GLOBAL_ERROR) && apiError.kind !== 'validation') {
        notifier.error(apiError.userError);
      }
      return throwError(() => apiError);
    }),
  );
};

export const retryInterceptor: HttpInterceptorFn = (request, next) => {
  if (request.context.get(NO_RETRY) || !isRetryable(request)) {
    return next(request);
  }
  const delays = inject(APP_CONFIG).httpRetryDelaysMs;
  return next(request).pipe(
    retry({
      count: delays.length,
      delay: (error: unknown, retryCount) => {
        if (!(error instanceof HttpErrorResponse) || !TRANSIENT_STATUSES.has(error.status)) {
          return throwError(() => error);
        }
        return timer(retryDelayMs(error, delays[retryCount - 1] ?? 0, Math.random));
      },
    }),
  );
};

export const TASKFLOW_INTERCEPTORS: readonly HttpInterceptorFn[] = [
  tracingInterceptor,
  loadingInterceptor,
  errorInterceptor,
  retryInterceptor,
];
