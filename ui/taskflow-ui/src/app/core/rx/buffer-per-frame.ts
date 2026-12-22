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

export function bufferPerFrame<T>(schedule: FrameScheduler): OperatorFunction<T, T[]> {
  return (source) =>
    new Observable<T[]>((subscriber) => {
      let buffer: T[] = [];
      let cancelFrame: (() => void) | null = null;

      const flush = (): void => {
        cancelFrame = null;
        if (buffer.length > 0) {
          const batch = buffer;
          buffer = [];
          subscriber.next(batch);
        }
      };

      const subscription = source.subscribe({
        next: (value) => {
          buffer.push(value);
          cancelFrame ??= schedule(flush);
        },
        error: (error: unknown) => {
          cancelFrame?.();
          flush();
          subscriber.error(error);
        },
        complete: () => {
          cancelFrame?.();
          flush();
          subscriber.complete();
        },
      });

      return () => {
        cancelFrame?.();
        subscription.unsubscribe();
      };
    });
}
