import { Injectable, inject } from '@angular/core';
import { PageVisibility } from '@core/browser/page-visibility';
import { EMPTY, type Observable, map, share, switchMap, timer } from 'rxjs';

export const CLOCK_TICK_MS = 1_000;

@Injectable({ providedIn: 'root' })
export class Clock {
  readonly now$: Observable<number> = inject(PageVisibility).visible$.pipe(
    switchMap((visible) => (visible ? timer(0, CLOCK_TICK_MS) : EMPTY)),
    map(() => Date.now()),
    share(),
  );

  now(): number {
    return Date.now();
  }
}
