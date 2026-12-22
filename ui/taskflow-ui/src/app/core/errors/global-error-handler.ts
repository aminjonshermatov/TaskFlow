import { type ErrorHandler, Injectable, inject } from '@angular/core';
import { toUserError } from '@core/http/api-error';
import { Notifier } from '@core/notifications/notifier';

@Injectable()
export class GlobalErrorHandler implements ErrorHandler {
  private readonly notifier = inject(Notifier);

  handleError(error: unknown): void {
    console.error(error);
    this.notifier.error(toUserError(error));
  }
}
