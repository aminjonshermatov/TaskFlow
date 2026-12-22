import { Injectable, Injector, inject } from '@angular/core';
import type { UserError } from '@shared/ui/error-text';

export const NOTIFICATION_DURATION_MS = 5_000;

@Injectable({ providedIn: 'root' })
export class Notifier {
  private readonly injector = inject(Injector);
  private lastKey: string | null = null;
  private lastShownAt = Number.NEGATIVE_INFINITY;

  error(error: UserError): void {
    const key = `${error.message}\n${error.detail ?? ''}`;
    const now = performance.now();
    if (key === this.lastKey && now - this.lastShownAt < NOTIFICATION_DURATION_MS) {
      return;
    }
    this.lastKey = key;
    this.lastShownAt = now;

    Promise.all([import('@angular/material/snack-bar'), import('./error-snack')])
      .then(([{ MatSnackBar }, { ErrorSnack }]) =>
        this.injector.get(MatSnackBar).openFromComponent(ErrorSnack, {
          data: error,
          duration: NOTIFICATION_DURATION_MS,
        }),
      )
      .catch((snackBarError: unknown) => {
        console.error(snackBarError);
      });
  }
}
