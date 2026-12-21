import { DOCUMENT, Directive, Injectable, inject, input } from '@angular/core';
import { type PreloadingStrategy, type Route } from '@angular/router';
import { NEVER, Observable, Subject, filter, race, switchMap, take } from 'rxjs';

export const IDLE_PRELOAD_TIMEOUT_MS = 10_000;
const IDLE_FALLBACK_DELAY_MS = 2_000;

interface NetworkInformationLike {
  readonly saveData?: boolean;
}

@Injectable({ providedIn: 'root' })
export class IntentPreloading implements PreloadingStrategy {
  private readonly window = inject(DOCUMENT).defaultView;
  private readonly intents = new Subject<string>();

  preload(route: Route, load: () => Observable<unknown>): Observable<unknown> {
    const path = route.path ?? '';
    return race(this.intents.pipe(filter((requested) => requested === path)), this.whenIdle()).pipe(
      take(1),
      switchMap(() => load()),
    );
  }

  request(path: string): void {
    this.intents.next(path);
  }

  private whenIdle(): Observable<unknown> {
    const window = this.window;
    const connection = (window?.navigator as { connection?: NetworkInformationLike } | undefined)
      ?.connection;
    if (window === null || connection?.saveData === true) {
      return NEVER;
    }
    return new Observable<void>((subscriber) => {
      const fire = (): void => {
        subscriber.next();
        subscriber.complete();
      };
      if (typeof window.requestIdleCallback === 'function') {
        const handle = window.requestIdleCallback(fire, { timeout: IDLE_PRELOAD_TIMEOUT_MS });
        return () => {
          window.cancelIdleCallback(handle);
        };
      }
      const handle = window.setTimeout(fire, IDLE_FALLBACK_DELAY_MS);
      return () => {
        window.clearTimeout(handle);
      };
    });
  }
}

@Directive({
  selector: '[tfPreload]',
  host: {
    '(mouseenter)': 'request()',
    '(focusin)': 'request()',
    '(touchstart)': 'request()',
  },
})
export class PreloadOnIntent {
  private readonly preloading = inject(IntentPreloading);

  readonly tfPreload = input.required<string>();

  protected request(): void {
    this.preloading.request(this.tfPreload());
  }
}
