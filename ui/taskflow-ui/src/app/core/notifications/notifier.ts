import { Injectable, Injector, inject } from '@angular/core';

export const NOTIFICATION_DURATION_MS = 5_000;

@Injectable({ providedIn: 'root' })
export class Notifier {
  private readonly injector = inject(Injector);
  private lastMessage: string | null = null;
  private lastShownAt = Number.NEGATIVE_INFINITY;

  error(message: string): void {
    const now = performance.now();
    if (message === this.lastMessage && now - this.lastShownAt < NOTIFICATION_DURATION_MS) {
      return;
    }
    this.lastMessage = message;
    this.lastShownAt = now;

    import('@angular/material/snack-bar')
      .then(({ MatSnackBar }) =>
        this.injector.get(MatSnackBar).open(message, $localize`:@@notifications.dismiss:Закрыть`, {
          duration: NOTIFICATION_DURATION_MS,
        }),
      )
      .catch((snackBarError: unknown) => {
        console.error(snackBarError);
      });
  }
}
