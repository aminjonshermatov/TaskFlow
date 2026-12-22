import { type ErrorHandler, Injectable, Injector, inject } from '@angular/core';

export const ERROR_SNACKBAR_THROTTLE_MS = 5_000;

@Injectable()
export class GlobalErrorHandler implements ErrorHandler {
  private readonly injector = inject(Injector);
  private lastShownAt = Number.NEGATIVE_INFINITY;

  handleError(error: unknown): void {
    console.error(error);

    const now = performance.now();
    if (now - this.lastShownAt < ERROR_SNACKBAR_THROTTLE_MS) {
      return;
    }
    this.lastShownAt = now;

    import('@angular/material/snack-bar')
      .then(({ MatSnackBar }) =>
        this.injector
          .get(MatSnackBar)
          .open(
            $localize`:@@errors.unexpected:Что-то пошло не так. Подробности — в консоли браузера.`,
            $localize`:@@errors.dismiss:Закрыть`,
            { duration: ERROR_SNACKBAR_THROTTLE_MS },
          ),
      )
      .catch((snackBarError: unknown) => {
        console.error(snackBarError);
      });
  }
}
