import { computed, inject } from '@angular/core';
import { Api } from '@core/api/generated/api';
import { getJobLogs } from '@core/api/generated/fn/jobs/get-job-logs';
import type { JobLogEndHttpResponse } from '@core/api/generated/models/job-log-end-http-response';
import type { JobLogPageHttpResponse } from '@core/api/generated/models/job-log-page-http-response';
import { type JobLogStreamMessages, jobLogStream } from '@core/api/sse-streams';
import { toUserError } from '@core/http/api-error';
import type { UserError } from '@shared/ui/error-text';
import { SHOWS_OWN_ERRORS } from '@core/http/request-options';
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
  keepNewest,
  linesFromEvent,
  mergeLines,
  reattach,
  sortLines,
} from '../../model/log-window';
import { EXPORT_PAGE_SIZE, archivedLines, withLoaded } from '../../model/log-export';

export const LOG_PAGE_SIZE = 500;
export const MAX_CATCH_UP_PAGES = Math.ceil(MAX_LOG_LINES / LOG_PAGE_SIZE);
export const LOG_STREAM_RETRY_MS = 5_000;
export const RECENT_LINES = 1_000;
export const WINDOW_LINES = MAX_LOG_LINES - RECENT_LINES;

interface LogState {
  readonly jobId: string | null;
  readonly attempt: number | null;
  readonly lastAttempt: number;
  readonly latestSeen: number;
  readonly window: LogWindow;
  readonly endStatus: JobLogEndHttpResponse['status'] | null;
  readonly opened: boolean;
  readonly loadingOlder: boolean;
  readonly historyError: UserError | null;
  readonly following: boolean;
  readonly newCount: number;
  readonly evict: EvictSide;
  readonly _recent: readonly LogLine[];
}

const initialState: LogState = {
  jobId: null,
  attempt: null,
  lastAttempt: 0,
  latestSeen: 0,
  window: EMPTY_LOG_WINDOW,
  endStatus: null,
  opened: false,
  loadingOlder: false,
  historyError: null,
  following: true,
  newCount: 0,
  evict: 'top',
  _recent: [],
};

function lastKey(window: LogWindow): LogKey | undefined {
  return window.atTail ? window.lines.at(-1) : (window.tail.at(-1) ?? window.lines.at(-1));
}

export const LogStore = signalStore(
  withState(initialState),
  withComputed((store) => ({
    rows: computed(() =>
      buildRows(
        store.window(),
        store.attempt() !== null && store.attempt() === store.lastAttempt()
          ? store.endStatus()
          : null,
      ),
    ),
    lineCount: computed(() => store.window().lines.length + store.window().tail.length),
    linesInMemory: computed(
      () => store.window().lines.length + store.window().tail.length + store._recent().length,
    ),
  })),
  withMethods(
    (store, api = inject(Api), sse = inject(SseClient), frame = inject(FRAME_SCHEDULER)) => {
      let generation = 0;
      let retryHistory: (() => void) | null = null;
      let pendingGap: LogKey | null = null;

      const withoutAttempt = (lines: readonly LogLine[], attempt: number): readonly LogLine[] =>
        lines.some((line) => line.attempt === attempt)
          ? lines.filter((line) => line.attempt !== attempt)
          : lines;

      const ownLines = (lines: readonly LogLine[], attempt: number): readonly LogLine[] =>
        lines.filter((line) => line.attempt === attempt);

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
            SHOWS_OWN_ERRORS,
          ),
        );

      const failed = (error: unknown, again: () => void): void => {
        retryHistory = again;
        patchState(store, {
          historyError: toUserError(error),
        });
      };

      const catchUp = async (id: string, gapAfter: LogKey | null): Promise<void> => {
        const attempt = store.attempt();
        if (attempt === null) {
          return;
        }
        const run = generation;
        let fetched: readonly LogLine[] =
          gapAfter === null ? ownLines(store._recent(), attempt) : [];
        let before: LogKey | undefined = { attempt: attempt + 1, seq: 0 };
        let reached = false;
        let exhausted = false;
        try {
          for (let page = 0; page < MAX_CATCH_UP_PAGES; page++) {
            const response = await fetchPage(id, before);
            if (run !== generation) {
              return;
            }
            fetched = [...ownLines(response.lines, attempt), ...fetched];
            const first = response.lines[0];
            const crossed = first !== undefined && first.attempt < attempt;
            if (response.nextBefore === null || first === undefined || crossed) {
              exhausted = response.nextBefore === null || crossed;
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
          window: applyCatchUp(store.window(), fetched, gapAfter, reached, exhausted, WINDOW_LINES),
          historyError: null,
          _recent: withoutAttempt(store._recent(), attempt),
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
          const batch: readonly LogLine[] = lines.splice(0);
          const others = batch.filter((line) => line.attempt !== store.attempt());
          if (others.length > 0) {
            patchState(store, {
              _recent: keepNewest(mergeLines(store._recent(), sortLines(others)), RECENT_LINES),
            });
          }
          const latest = batch.reduce(
            (max, line) => Math.max(max, line.attempt),
            store.latestSeen(),
          );
          if (latest !== store.latestSeen()) {
            patchState(store, { latestSeen: latest });
          }
          const attempt = store.attempt();
          const own = attempt === null ? [] : ownLines(batch, attempt);
          if (own.length === 0) {
            return;
          }
          const before = store.window();
          const last = lastKey(before);
          const fresh =
            last === undefined
              ? own.length
              : own.filter((line) => compareKeys(line, last) > 0).length;
          patchState(store, {
            window: applyLive(before, own, store.evict(), WINDOW_LINES),
            newCount: store.following() ? 0 : store.newCount() + fresh,
          });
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
        const attempt = store.attempt();
        const window = store.window();
        const first = window.lines[0];
        if (
          id === null ||
          attempt === null ||
          first === undefined ||
          window.historyDone ||
          store.loadingOlder()
        ) {
          return;
        }
        const run = generation;
        patchState(store, { loadingOlder: true });
        try {
          const page = await fetchPage(id, first);
          if (run === generation) {
            const own = ownLines(page.lines, attempt);
            const crossed = own.length < page.lines.length;
            patchState(store, {
              window: applyOlder(
                store.window(),
                own,
                page.nextBefore === null || crossed,
                WINDOW_LINES,
              ),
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
        async exportLines(attempt?: number): Promise<readonly LogLine[]> {
          const id = store.jobId();
          if (id === null) {
            return [];
          }
          const archived = await archivedLines(
            (before) =>
              firstValueFrom(
                api.invoke(
                  getJobLogs,
                  {
                    jobId: id,
                    limit: EXPORT_PAGE_SIZE,
                    ...(before === undefined
                      ? {}
                      : { beforeAttempt: before.attempt, beforeSeq: before.seq }),
                  },
                  SHOWS_OWN_ERRORS,
                ),
              ),
            attempt,
          );
          const window = store.window();
          return withLoaded(
            archived,
            [...window.lines, ...window.tail, ...store._recent()],
            attempt,
          );
        },
        selectAttempt(attempt: number): void {
          const id = store.jobId();
          if (attempt === store.attempt()) {
            return;
          }
          const leaving = store.window();
          const leavingLines = leaving.atTail ? leaving.lines : leaving.tail;
          const recent = keepNewest(
            mergeLines(store._recent(), keepNewest(leavingLines, RECENT_LINES)),
            RECENT_LINES,
          );
          generation++;
          retryHistory = null;
          pendingGap = null;
          patchState(store, {
            attempt,
            _recent: recent,
            window: EMPTY_LOG_WINDOW,
            following: true,
            newCount: 0,
            loadingOlder: false,
            historyError: null,
          });
          if (id !== null && store.opened()) {
            void catchUp(id, null);
          }
        },
        setLastAttempt(lastAttempt: number): void {
          if (lastAttempt !== store.lastAttempt()) {
            patchState(store, { lastAttempt });
          }
        },
        retryHistory(): void {
          const again = retryHistory;
          retryHistory = null;
          patchState(store, { historyError: null });
          again?.();
        },
        follow(): void {
          patchState(store, {
            window: reattach(store.window(), WINDOW_LINES),
            following: true,
            newCount: 0,
          });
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
