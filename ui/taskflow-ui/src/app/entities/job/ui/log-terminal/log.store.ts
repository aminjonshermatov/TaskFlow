import { computed, inject } from '@angular/core';
import { Api } from '@core/api/generated/api';
import { getJobLogs } from '@core/api/generated/fn/jobs/get-job-logs';
import type { JobLogEndHttpResponse } from '@core/api/generated/models/job-log-end-http-response';
import type { JobLogPageHttpResponse } from '@core/api/generated/models/job-log-page-http-response';
import { type JobLogStreamMessages, jobLogStream } from '@core/api/sse-streams';
import { ApiError } from '@core/http/api-error';
import { requestContext } from '@core/http/request-options';
import { FRAME_SCHEDULER, bufferPerFrame } from '@core/rx/buffer-per-frame';
import { SseClient, type SseNotification } from '@core/sse/sse-client';
import { patchState, signalStore, withComputed, withMethods, withState } from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import { defer, firstValueFrom, pipe, retry, switchMap, tap, timer } from 'rxjs';
import {
  EMPTY_LOG_WINDOW,
  type EvictSide,
  type LogKey,
  type LogLine,
  type LogWindow,
  MAX_LOG_LINES,
  applyCatchUp,
  applyLive,
  applyOlder,
  buildRows,
  compareKeys,
  linesFromEvent,
  reattach,
} from '../../model/log-window';

export const LOG_PAGE_SIZE = 500;
export const MAX_CATCH_UP_PAGES = Math.ceil(MAX_LOG_LINES / LOG_PAGE_SIZE);
export const LOG_STREAM_RETRY_MS = 5_000;

const HISTORY = requestContext({ noGlobalError: true });

interface LogState {
  readonly jobId: string | null;
  readonly window: LogWindow;
  readonly endStatus: JobLogEndHttpResponse['status'] | null;
  readonly opened: boolean;
  readonly loadingOlder: boolean;
  readonly historyError: string | null;
  readonly following: boolean;
  readonly newCount: number;
  readonly evict: EvictSide;
}

const initialState: LogState = {
  jobId: null,
  window: EMPTY_LOG_WINDOW,
  endStatus: null,
  opened: false,
  loadingOlder: false,
  historyError: null,
  following: true,
  newCount: 0,
  evict: 'top',
};

function lastKey(window: LogWindow): LogKey | undefined {
  return window.atTail ? window.lines.at(-1) : (window.tail.at(-1) ?? window.lines.at(-1));
}

export const LogStore = signalStore(
  withState(initialState),
  withComputed((store) => ({
    rows: computed(() => buildRows(store.window(), store.endStatus())),
    lineCount: computed(() => store.window().lines.length + store.window().tail.length),
  })),
  withMethods(
    (store, api = inject(Api), sse = inject(SseClient), frame = inject(FRAME_SCHEDULER)) => {
      let generation = 0;
      let retryHistory: (() => void) | null = null;
      let pendingGap: LogKey | null = null;

      const fetchPage = (id: string, before: LogKey | undefined): Promise<JobLogPageHttpResponse> =>
        firstValueFrom(
          api.invoke(
            getJobLogs,
            {
              jobId: id,
              limit: LOG_PAGE_SIZE,
              ...(before === undefined
                ? {}
                : { beforeAttempt: before.attempt, beforeSeq: before.seq }),
            },
            HISTORY,
          ),
        );

      const failed = (error: unknown, again: () => void): void => {
        retryHistory = again;
        patchState(store, {
          historyError: error instanceof ApiError ? error.userMessage : String(error),
        });
      };

      const catchUp = async (id: string, gapAfter: LogKey | null): Promise<void> => {
        const run = generation;
        let fetched: LogLine[] = [];
        let before: LogKey | undefined;
        let reached = false;
        let exhausted = false;
        try {
          for (let page = 0; page < MAX_CATCH_UP_PAGES; page++) {
            const response = await fetchPage(id, before);
            if (run !== generation) {
              return;
            }
            fetched = [...response.lines, ...fetched];
            const first = response.lines[0];
            if (response.nextBefore === null || first === undefined) {
              exhausted = response.nextBefore === null;
              reached = gapAfter !== null;
              break;
            }
            if (gapAfter === null) {
              break;
            }
            if (compareKeys(first, gapAfter) <= 0) {
              reached = true;
              break;
            }
            before = response.nextBefore;
          }
        } catch (error: unknown) {
          if (run === generation) {
            failed(error, () => void catchUp(id, gapAfter));
          }
          return;
        }
        patchState(store, {
          window: applyCatchUp(store.window(), fetched, gapAfter, reached, exhausted),
          historyError: null,
        });
      };

      const applyNotifications = (
        id: string,
        notifications: readonly SseNotification<JobLogStreamMessages>[],
        gap: { pending: boolean },
      ): void => {
        const lines: LogLine[] = [];
        let endStatus = store.endStatus();
        const flushLines = (): void => {
          if (lines.length === 0) {
            return;
          }
          const before = store.window();
          const last = lastKey(before);
          const fresh =
            last === undefined
              ? lines.length
              : lines.filter((line) => compareKeys(line, last) > 0).length;
          patchState(store, {
            window: applyLive(before, [...lines], store.evict()),
            newCount: store.following() ? 0 : store.newCount() + fresh,
          });
          lines.length = 0;
        };
        for (const notification of notifications) {
          if (notification.type === 'reconnecting') {
            flushLines();
            gap.pending = true;
          } else if (notification.type === 'open') {
            flushLines();
            if (!store.opened()) {
              patchState(store, { opened: true });
              void catchUp(id, null);
            } else if (gap.pending) {
              const gapAfter = lastKey(store.window()) ?? null;
              gap.pending = false;
              if (store.window().atTail) {
                void catchUp(id, gapAfter);
              } else {
                pendingGap = gapAfter;
              }
            }
          } else if (notification.event === 'log') {
            lines.push(...linesFromEvent(notification.data));
          } else {
            endStatus = notification.data.status;
          }
        }
        flushLines();
        if (endStatus !== store.endStatus()) {
          patchState(store, { endStatus });
        }
      };

      const loadOlder = async (): Promise<void> => {
        const id = store.jobId();
        const window = store.window();
        const first = window.lines[0];
        if (id === null || first === undefined || window.historyDone || store.loadingOlder()) {
          return;
        }
        const run = generation;
        patchState(store, { loadingOlder: true });
        try {
          const page = await fetchPage(id, first);
          if (run === generation) {
            patchState(store, {
              window: applyOlder(store.window(), page.lines, page.nextBefore === null),
              historyError: null,
            });
          }
        } catch (error: unknown) {
          if (run === generation) {
            failed(error, () => void loadOlder());
          }
        } finally {
          if (run === generation) {
            patchState(store, { loadingOlder: false });
          }
        }
      };

      const stream = (id: string) => {
        const gap = { pending: false };
        return defer(() => sse.connect(jobLogStream(id))).pipe(
          tap({
            error: () => {
              gap.pending = true;
            },
          }),
          retry({ delay: () => timer(LOG_STREAM_RETRY_MS) }),
          bufferPerFrame(frame),
          tap((notifications) => {
            applyNotifications(id, notifications, gap);
          }),
        );
      };

      return {
        show: rxMethod<string>(
          pipe(
            tap((id) => {
              generation++;
              retryHistory = null;
              pendingGap = null;
              patchState(store, { ...initialState, jobId: id });
            }),
            switchMap((id) => stream(id)),
          ),
        ),
        loadOlder,
        retryHistory(): void {
          const again = retryHistory;
          retryHistory = null;
          patchState(store, { historyError: null });
          again?.();
        },
        follow(): void {
          patchState(store, { window: reattach(store.window()), following: true, newCount: 0 });
          const id = store.jobId();
          if (pendingGap !== null && id !== null) {
            const gapAfter = pendingGap;
            pendingGap = null;
            void catchUp(id, gapAfter);
          }
        },
        setFollowing(following: boolean): void {
          if (following !== store.following()) {
            patchState(store, following ? { following, newCount: 0 } : { following });
          }
        },
        setEvictSide(evict: EvictSide): void {
          if (evict !== store.evict()) {
            patchState(store, { evict });
          }
        },
      };
    },
  ),
);
