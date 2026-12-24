import { DOCUMENT } from '@angular/common';
import {
  ApplicationRef,
  type EnvironmentProviders,
  Injectable,
  Injector,
  inject,
  makeEnvironmentProviders,
  provideAppInitializer,
} from '@angular/core';
import { APP_CONFIG, type AppConfig } from '@core/config/app-config';
import type { RequestTracer } from './request-tracer';

@Injectable({ providedIn: 'root' })
export class BrowserTracing {
  private loaded: RequestTracer | null = null;

  get tracer(): RequestTracer | null {
    return this.loaded;
  }

  async load(config: AppConfig, origin: string): Promise<void> {
    const tracing = config.tracing;
    if (tracing === undefined || this.loaded !== null) {
      return;
    }
    const { createOtelRequestTracer } = await import('./otel-request-tracer');
    this.loaded = createOtelRequestTracer({
      endpoint: tracing.endpoint,
      sampleRatio: tracing.sampleRatio,
      apiBaseUrl: config.apiBaseUrl,
      origin,
    });
  }
}

export function provideBrowserTracing(): EnvironmentProviders {
  return makeEnvironmentProviders([
    provideAppInitializer(() => {
      const injector = inject(Injector);
      const tracing = inject(BrowserTracing);
      const origin = inject(DOCUMENT).location.origin;
      inject(ApplicationRef)
        .whenStable()
        .then(() => tracing.load(injector.get(APP_CONFIG), origin))
        .catch((error: unknown) => {
          console.error(error);
        });
    }),
  ]);
}
