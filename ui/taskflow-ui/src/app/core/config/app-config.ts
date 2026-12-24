import {
  type EnvironmentProviders,
  InjectionToken,
  makeEnvironmentProviders,
  provideAppInitializer,
} from '@angular/core';

export interface TracingConfig {
  readonly endpoint: string;
  readonly sampleRatio: number;
}

export interface AppConfig {
  readonly apiBaseUrl: string;
  readonly httpRetryDelaysMs: readonly number[];
  readonly workersPollIntervalMs: number;
  readonly tracing?: TracingConfig;
}

export const APP_CONFIG = new InjectionToken<AppConfig>('APP_CONFIG');

export class AppConfigError extends Error {
  override readonly name = 'AppConfigError';
}

export const DEFAULT_HTTP_RETRY_DELAYS_MS: readonly number[] = [500, 1_000, 2_000];
export const DEFAULT_WORKERS_POLL_INTERVAL_MS = 5_000;
export const DEFAULT_TRACES_ENDPOINT = '/otlp/v1/traces';
export const DEFAULT_TRACE_SAMPLE_RATIO = 1;
const MAX_RETRIES = 10;
const MAX_RETRY_DELAY_MS = 60_000;
const MIN_POLL_INTERVAL_MS = 1_000;
const MAX_POLL_INTERVAL_MS = 60_000;
const ABSOLUTE_HTTP_URL = /^https?:\/\/[^/]/i;
const ROOT_RELATIVE_PATH = /^\/(?!\/)/;

export function parseAppConfig(raw: unknown): AppConfig {
  if (typeof raw !== 'object' || raw === null || Array.isArray(raw)) {
    throw new AppConfigError('config.json must contain a JSON object');
  }
  const { apiBaseUrl, httpRetryDelaysMs, workersPollIntervalMs, tracesEndpoint, traceSampleRatio } =
    raw as Record<string, unknown>;
  const config: AppConfig = {
    apiBaseUrl: parseApiBaseUrl(apiBaseUrl),
    httpRetryDelaysMs: parseRetryDelays(httpRetryDelaysMs),
    workersPollIntervalMs: parsePollInterval(workersPollIntervalMs),
  };
  const endpoint = parseTracesEndpoint(tracesEndpoint);
  const sampleRatio = parseSampleRatio(traceSampleRatio);
  return endpoint === '' ? config : { ...config, tracing: { endpoint, sampleRatio } };
}

function parseTracesEndpoint(value: unknown): string {
  if (value === undefined) {
    return DEFAULT_TRACES_ENDPOINT;
  }
  const endpoint = typeof value === 'string' ? value.trim() : null;
  if (
    endpoint === null ||
    (endpoint !== '' && !ROOT_RELATIVE_PATH.test(endpoint) && !ABSOLUTE_HTTP_URL.test(endpoint))
  ) {
    throw new AppConfigError(
      'config.json: "tracesEndpoint" must be empty (tracing off), a path starting with "/" or an http(s) URL',
    );
  }
  return endpoint;
}

function parseSampleRatio(value: unknown): number {
  if (value === undefined) {
    return DEFAULT_TRACE_SAMPLE_RATIO;
  }
  if (typeof value !== 'number' || !Number.isFinite(value) || value < 0 || value > 1) {
    throw new AppConfigError('config.json: "traceSampleRatio" must be a number from 0 to 1');
  }
  return value;
}

function parsePollInterval(value: unknown): number {
  if (value === undefined) {
    return DEFAULT_WORKERS_POLL_INTERVAL_MS;
  }
  if (
    typeof value !== 'number' ||
    !Number.isInteger(value) ||
    value < MIN_POLL_INTERVAL_MS ||
    value > MAX_POLL_INTERVAL_MS
  ) {
    throw new AppConfigError(
      `config.json: "workersPollIntervalMs" must be a whole number of milliseconds from ${String(MIN_POLL_INTERVAL_MS)} to ${String(MAX_POLL_INTERVAL_MS)}`,
    );
  }
  return value;
}

function parseApiBaseUrl(value: unknown): string {
  if (typeof value !== 'string') {
    throw new AppConfigError('config.json: "apiBaseUrl" must be a string');
  }
  const normalized = value.trim().replace(/\/+$/, '');
  if (normalized !== '' && !ABSOLUTE_HTTP_URL.test(normalized)) {
    throw new AppConfigError(
      `config.json: "apiBaseUrl" must be empty (same origin) or the coordinator's http(s) origin, got "${value}"`,
    );
  }
  return normalized;
}

function parseRetryDelays(value: unknown): readonly number[] {
  if (value === undefined) {
    return DEFAULT_HTTP_RETRY_DELAYS_MS;
  }
  if (
    !Array.isArray(value) ||
    value.length > MAX_RETRIES ||
    !value.every(
      (delay): delay is number =>
        Number.isInteger(delay) &&
        (delay as number) >= 0 &&
        (delay as number) <= MAX_RETRY_DELAY_MS,
    )
  ) {
    throw new AppConfigError(
      `config.json: "httpRetryDelaysMs" must be at most ${String(MAX_RETRIES)} whole numbers of milliseconds from 0 to ${String(MAX_RETRY_DELAY_MS)}`,
    );
  }
  return value;
}

export async function loadAppConfig(
  url: string,
  fetchFn: typeof fetch = fetch,
): Promise<AppConfig> {
  const response = await fetchFn(url, { cache: 'no-cache' });
  if (!response.ok) {
    throw new AppConfigError(`Failed to load ${url}: HTTP ${String(response.status)}`);
  }
  return parseAppConfig(await response.json());
}

export function provideAppConfig(url = 'config.json'): EnvironmentProviders {
  let loaded: AppConfig | undefined;
  return makeEnvironmentProviders([
    provideAppInitializer(async () => {
      loaded = await loadAppConfig(url);
    }),
    {
      provide: APP_CONFIG,
      useFactory: (): AppConfig => {
        if (loaded === undefined) {
          throw new AppConfigError('APP_CONFIG was injected before config.json was loaded');
        }
        return loaded;
      },
    },
  ]);
}
