import { Injectable, InjectionToken, inject } from '@angular/core';
import { Observable } from 'rxjs';
import type { PrepareMessage, PrepareSource } from './prepare-protocol';

export type PrepareEvent = Exclude<PrepareMessage, { type: 'error' }>;

export const PREPARE_WORKER = new InjectionToken<() => Worker>('PREPARE_WORKER', {
  providedIn: 'root',
  factory: () => () =>
    new Worker(new URL('./prepare-resource.worker', import.meta.url), { type: 'module' }),
});

export class PrepareFailedError extends Error {
  override readonly name = 'PrepareFailedError';
}

@Injectable({ providedIn: 'root' })
export class ResourcePreparer {
  private readonly createWorker = inject(PREPARE_WORKER);

  prepare(source: PrepareSource): Observable<PrepareEvent> {
    return new Observable<PrepareEvent>((subscriber) => {
      const worker = this.createWorker();
      worker.onmessage = ({ data }: MessageEvent<PrepareMessage>) => {
        if (data.type === 'error') {
          subscriber.error(new PrepareFailedError(data.message));
          return;
        }
        subscriber.next(data);
        if (data.type === 'done') {
          subscriber.complete();
        }
      };
      worker.onerror = (event) => {
        event.preventDefault();
        subscriber.error(new PrepareFailedError(event.message));
      };
      worker.postMessage(source);
      return () => {
        worker.terminate();
      };
    });
  }
}
