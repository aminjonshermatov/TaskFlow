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

export function parseAppConfig(raw: unknown): AppConfig {
  if (typeof raw !== 'object' || raw === null) {
    throw new AppConfigError('config.json must contain a JSON object');
  }
  const { apiBaseUrl } = raw as Record<string, unknown>;
  if (typeof apiBaseUrl !== 'string' || apiBaseUrl.trim() === '') {
    throw new AppConfigError('config.json: "apiBaseUrl" must be a non-empty string');
  }
  return { apiBaseUrl: apiBaseUrl.replace(/\/+$/, '') };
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
