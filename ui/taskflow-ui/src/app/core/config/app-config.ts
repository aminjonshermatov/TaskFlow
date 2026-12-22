import {
  type EnvironmentProviders,
  InjectionToken,
  makeEnvironmentProviders,
  provideAppInitializer,
} from '@angular/core';

export interface AppConfig {
  readonly apiBaseUrl: string;
}

export const APP_CONFIG = new InjectionToken<AppConfig>('APP_CONFIG');

export class AppConfigError extends Error {
  override readonly name = 'AppConfigError';
}

const SAME_ORIGIN_PATH = /^\/(?!\/)/;
const ABSOLUTE_HTTP_URL = /^https?:\/\/[^/]/i;

export function parseAppConfig(raw: unknown): AppConfig {
  if (typeof raw !== 'object' || raw === null || Array.isArray(raw)) {
    throw new AppConfigError('config.json must contain a JSON object');
  }
  const { apiBaseUrl } = raw as Record<string, unknown>;
  if (typeof apiBaseUrl !== 'string') {
    throw new AppConfigError('config.json: "apiBaseUrl" must be a string');
  }
  const normalized = apiBaseUrl.trim().replace(/\/+$/, '');
  if (
    normalized !== '' &&
    !SAME_ORIGIN_PATH.test(normalized) &&
    !ABSOLUTE_HTTP_URL.test(normalized)
  ) {
    throw new AppConfigError(
      `config.json: "apiBaseUrl" must be empty (same origin), a path starting with "/" or an http(s) URL, got "${apiBaseUrl}"`,
    );
  }
  return { apiBaseUrl: normalized };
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
