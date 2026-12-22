import { Injectable, InjectionToken, inject } from '@angular/core';
import type { SseStreamSpec } from '@core/api/sse-streams';
import { APP_CONFIG } from '@core/config/app-config';
import { Observable } from 'rxjs';

export interface EventSourceLike {
  readonly readyState: number;
  addEventListener(type: string, listener: (event: Event) => void): void;
  removeEventListener(type: string, listener: (event: Event) => void): void;
  close(): void;
}

export const EVENT_SOURCE = new InjectionToken<(url: string) => EventSourceLike>('EVENT_SOURCE', {
  providedIn: 'root',
  factory: () => (url: string) => new EventSource(url),
});

const READY_STATE_CLOSED = 2;

export type SseMessage<M> = {
  readonly [K in keyof M & string]: {
    readonly type: 'message';
    readonly event: K;
    readonly data: M[K];
  };
}[keyof M & string];

export type SseNotification<M> =
  { readonly type: 'open' } | { readonly type: 'reconnecting' } | SseMessage<M>;

export class SseClosedError extends Error {
  override readonly name = 'SseClosedError';
}

export class SseParseError extends Error {
  override readonly name = 'SseParseError';
}

export class SseStaleError extends Error {
  override readonly name = 'SseStaleError';
}

export const KEEP_ALIVE_EVENT = 'ping';
export const SSE_STALE_AFTER_MS = 45_000;

@Injectable({ providedIn: 'root' })
export class SseClient {
  private readonly apiBaseUrl = inject(APP_CONFIG).apiBaseUrl;
  private readonly createEventSource = inject(EVENT_SOURCE);

  connect<M>(stream: SseStreamSpec<M>): Observable<SseNotification<M>> {
    const url = `${this.apiBaseUrl}${stream.path}`;
    return new Observable<SseNotification<M>>((subscriber) => {
      const source = this.createEventSource(url);
      const listeners: [string, (event: Event) => void][] = [];
      let staleTimer: ReturnType<typeof setTimeout> | undefined;
      const resetStaleTimer = (): void => {
        clearTimeout(staleTimer);
        staleTimer = setTimeout(() => {
          subscriber.error(
            new SseStaleError(
              `${url} sent nothing for ${String(SSE_STALE_AFTER_MS)} ms, not even keep-alive`,
            ),
          );
        }, SSE_STALE_AFTER_MS);
      };
      const listen = (type: string, listener: (event: Event) => void): void => {
        const watched = (event: Event): void => {
          resetStaleTimer();
          listener(event);
        };
        source.addEventListener(type, watched);
        listeners.push([type, watched]);
      };

      resetStaleTimer();
      listen(KEEP_ALIVE_EVENT, () => undefined);
      listen('open', () => {
        subscriber.next({ type: 'open' });
      });
      listen('error', () => {
        if (source.readyState === READY_STATE_CLOSED) {
          subscriber.error(
            new SseClosedError(`The server closed ${url} and the browser will not reconnect`),
          );
        } else {
          subscriber.next({ type: 'reconnecting' });
        }
      });

      for (const event of stream.events) {
        listen(event, (message) => {
          let data: M[typeof event];
          try {
            data = JSON.parse((message as MessageEvent<string>).data) as M[typeof event];
          } catch (parseError: unknown) {
            subscriber.error(
              new SseParseError(`Event "${event}" from ${url} is not JSON`, { cause: parseError }),
            );
            return;
          }
          subscriber.next({ type: 'message', event, data } as SseMessage<M>);
          if (event === stream.completeOn) {
            subscriber.complete();
          }
        });
      }

      return () => {
        clearTimeout(staleTimer);
        for (const [type, listener] of listeners) {
          source.removeEventListener(type, listener);
        }
        source.close();
      };
    });
  }
}
