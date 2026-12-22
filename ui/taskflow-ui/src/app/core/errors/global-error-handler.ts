import { type ErrorHandler, Injectable, inject } from '@angular/core';
import { Notifier } from '@core/notifications/notifier';

@Injectable()
export class GlobalErrorHandler implements ErrorHandler {
  private readonly notifier = inject(Notifier);

  handleError(error: unknown): void {
    console.error(error);
    this.notifier.error(
      $localize`:@@errors.unexpected:Что-то пошло не так. Подробности — в консоли браузера.`,
    );
  }
}
