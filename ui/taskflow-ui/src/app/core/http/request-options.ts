import { HttpContext, HttpContextToken } from '@angular/common/http';

export const NO_RETRY = new HttpContextToken<boolean>(() => false);
export const SILENT = new HttpContextToken<boolean>(() => false);
export const NO_GLOBAL_ERROR = new HttpContextToken<boolean>(() => false);
export const NO_TRACE = new HttpContextToken<boolean>(() => false);

export interface RequestOptions {
  readonly noRetry?: boolean;
  readonly silent?: boolean;
  readonly noGlobalError?: boolean;
  readonly noTrace?: boolean;
}

export function requestContext(options: RequestOptions): HttpContext {
  const context = new HttpContext();
  if (options.noRetry === true) {
    context.set(NO_RETRY, true);
  }
  if (options.silent === true) {
    context.set(SILENT, true);
  }
  if (options.noGlobalError === true) {
    context.set(NO_GLOBAL_ERROR, true);
  }
  if (options.noTrace === true) {
    context.set(NO_TRACE, true);
  }
  return context;
}

export const SHOWS_OWN_ERRORS = requestContext({ noGlobalError: true });
export const BACKGROUND_REQUEST = requestContext({
  silent: true,
  noGlobalError: true,
  noTrace: true,
});
