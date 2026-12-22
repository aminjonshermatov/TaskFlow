import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { type EnvironmentProviders, makeEnvironmentProviders } from '@angular/core';
import { provideApi } from '@core/api/provide-api';
import { TASKFLOW_INTERCEPTORS } from './interceptors';

export function provideTaskFlowHttp(): EnvironmentProviders {
  return makeEnvironmentProviders([
    provideHttpClient(withInterceptors([...TASKFLOW_INTERCEPTORS])),
    provideApi(),
  ]);
}
