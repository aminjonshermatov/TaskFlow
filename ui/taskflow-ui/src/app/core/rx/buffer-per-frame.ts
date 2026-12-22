import { InjectionToken } from '@angular/core';
import { Observable, type OperatorFunction } from 'rxjs';

export type FrameScheduler = (callback: () => void) => () => void;

export const FRAME_SCHEDULER = new InjectionToken<FrameScheduler>('FRAME_SCHEDULER', {
  providedIn: 'root',
  factory: () => (callback) => {
    const handle = requestAnimationFrame(callback);
    return () => {
      cancelAnimationFrame(handle);
    };
  },
});

export const MAX_FRAME_WAIT_MS = 1_000;

export function bufferPerFrame<T>(
  schedule: FrameScheduler,
  maxWaitMs = MAX_FRAME_WAIT_MS,
): OperatorFunction<T, T[]> {
  return (source) =>
    new Observable<T[]>((subscriber) => {
      let buffer: T[] = [];
      let cancelFrame: (() => void) | null = null;
      let fallback: ReturnType<typeof setTimeout> | null = null;

      const cancelPending = (): void => {
        cancelFrame?.();
        cancelFrame = null;
        if (fallback !== null) {
          clearTimeout(fallback);
          fallback = null;
        }
      };

      const flush = (): void => {
        cancelPending();
        if (buffer.length > 0) {
          const batch = buffer;
          buffer = [];
          subscriber.next(batch);
        }
      };

      const subscription = source.subscribe({
        next: (value) => {
          buffer.push(value);
          if (cancelFrame === null) {
            cancelFrame = schedule(flush);
            fallback = setTimeout(flush, maxWaitMs);
          }
        },
        error: (error: unknown) => {
          flush();
          subscriber.error(error);
        },
        complete: () => {
          flush();
          subscriber.complete();
        },
      });

      return () => {
        cancelPending();
        subscription.unsubscribe();
      };
    });
}
