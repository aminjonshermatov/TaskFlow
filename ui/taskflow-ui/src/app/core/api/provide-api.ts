import { type EnvironmentProviders, inject, makeEnvironmentProviders } from '@angular/core';
import { APP_CONFIG } from '@core/config/app-config';
import { ApiConfiguration } from './generated/api-configuration';

export function provideApi(): EnvironmentProviders {
  return makeEnvironmentProviders([
    {
      provide: ApiConfiguration,
      useFactory: (): ApiConfiguration => {
        const configuration = new ApiConfiguration();
        configuration.rootUrl = inject(APP_CONFIG).apiBaseUrl;
        return configuration;
      },
    },
  ]);
}
