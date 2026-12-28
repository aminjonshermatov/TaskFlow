import {
  type ApplicationConfig,
  ErrorHandler,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import {
  TitleStrategy,
  provideRouter,
  withAutoCleanupInjectors,
  withComponentInputBinding,
  withPreloading,
  withViewTransitions,
} from '@angular/router';
import { provideAppConfig } from '@core/config/app-config';
import { GlobalErrorHandler } from '@core/errors/global-error-handler';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { provideIcons } from '@core/icons/icons';
import { AppTitleStrategy } from '@core/routing/app-title-strategy';
import { IntentPreloading } from '@core/routing/intent-preloading';
import { skipSamePageTransitions } from '@core/routing/view-transitions';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    { provide: ErrorHandler, useClass: GlobalErrorHandler },
    provideAppConfig(),
    provideTaskFlowHttp(),
    provideIcons(),
    provideRouter(
      routes,
      withComponentInputBinding(),
      withViewTransitions({ onViewTransitionCreated: skipSamePageTransitions }),
      withPreloading(IntentPreloading),
      withAutoCleanupInjectors(),
    ),
    { provide: TitleStrategy, useClass: AppTitleStrategy },
  ],
};
