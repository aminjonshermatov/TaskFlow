import { type ErrorHandler, Injectable, inject } from '@angular/core';
import { Notifier } from '@core/notifications/notifier';

export const UNEXPECTED_ERROR_MESSAGE = $localize`:@@errors.unexpected:Что-то пошло не так. Подробности — в консоли браузера.`;

@Injectable()
export class GlobalErrorHandler implements ErrorHandler {
  private readonly notifier = inject(Notifier);

  handleError(error: unknown): void {
    console.error(error);
    this.notifier.error({ message: UNEXPECTED_ERROR_MESSAGE, detail: null });
  }
}
