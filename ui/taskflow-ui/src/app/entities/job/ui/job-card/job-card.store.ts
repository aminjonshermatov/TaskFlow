import {
  type JobInputView,
  type JobOutputView,
  jobInputViews,
  jobOutputViews,
  sameInputs,
  sameOutputs,
} from '../../model/job-resources';
import { HttpStatusCode } from '@angular/common/http';
import { computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { Api } from '@core/api/generated/api';
import { cancelJob } from '@core/api/generated/fn/jobs/cancel-job';
import { getJob } from '@core/api/generated/fn/jobs/get-job';
import { pauseJob } from '@core/api/generated/fn/jobs/pause-job';
import { releaseJobSandbox } from '@core/api/generated/fn/jobs/release-job-sandbox';
import { resumeJob } from '@core/api/generated/fn/jobs/resume-job';
import { retryJob } from '@core/api/generated/fn/jobs/retry-job';
import type { JobHttpResponse } from '@core/api/generated/models/job-http-response';
import { ApiError, toUserError } from '@core/http/api-error';
import { Clock } from '@core/time/clock';
import { BACKGROUND_REQUEST, SHOWS_OWN_ERRORS } from '@core/http/request-options';
import type { UserError } from '@shared/ui/error-text';
import {
  setError,
  setLoaded,
  setLoading,
  withRequestStatus,
} from '@core/store/with-request-status';
import {
  patchState,
  signalStore,
  withComputed,
  withHooks,
  withMethods,
  withProps,
  withState,
} from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import {
  EMPTY,
  type Observable,
  Subject,
  asyncScheduler,
  catchError,
  delay,
  filter,
  merge,
  mergeMap,
  pipe,
  startWith,
  switchMap,
  tap,
  throttleTime,
  timer,
} from 'rxjs';
import { JobEvents } from '../../data/job-events';
import { JobsStore } from '../../data/jobs.store';
import { type Job, isAhead, isRetryable, isTerminal, progressOf } from '../../model/job';
import {
  type JobAttempt,
  heldUntil,
  mergeAttempts,
  mismatchedAttempt,
  pausedUntil,
} from '../../model/job-attempt';
import { TerminalWindows } from '../attempt-terminal/terminal-windows';
import type { RetryDownstream } from './retry-dialog';

export const ATTEMPTS_REFRESH_MS = 1_000;
export const PAUSE_ANSWER_MS = 5_000;

const NOT_FOUND: number = HttpStatusCode.NotFound;
const CONFLICT: number = HttpStatusCode.Conflict;

export type CancelState = 'idle' | 'requesting' | 'requested' | 'too-late';

export type PauseRequest = 'pause' | 'resume';

export type RetryState = 'idle' | 'requesting' | 'requested' | 'conflict';

interface RetryRequest {
  readonly downstream: RetryDownstream | null;
}

export interface JobParamView {
  readonly name: string;
  readonly value: string;
}

export function jobParamViews(
  params: Readonly<Record<string, string>> | null | undefined,
): readonly JobParamView[] {
  return Object.entries(params ?? {})
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([name, value]) => ({ name, value }));
}

function sameParam(a: JobParamView, b: JobParamView | undefined): boolean {
  if (b === undefined) {
    return false;
  }
  return a.name === b.name && a.value === b.value;
}

export function sameParams(a: readonly JobParamView[], b: readonly JobParamView[]): boolean {
  return a.length === b.length && a.every((param, index) => sameParam(param, b[index]));
}

interface JobCardState {
  readonly jobId: string | null;
  readonly switchingTo: string | null;
  readonly attempts: readonly JobAttempt[];
  readonly description: string | null;
  readonly params: readonly JobParamView[];
  readonly inputs: readonly JobInputView[];
  readonly outputs: readonly JobOutputView[];
  readonly terminalEnabled: boolean;
  readonly notFound: boolean;
  readonly cancelState: CancelState;
  readonly cancelError: UserError | null;
  readonly retryState: RetryState;
  readonly retryReopens: number;
  readonly retryError: UserError | null;
  readonly pauseRequest: PauseRequest | null;
  readonly pauseRefused: boolean;
  readonly pauseError: UserError | null;
  readonly releasingAttempt: number | null;
  readonly releaseError: UserError | null;
}

const initialState: JobCardState = {
  jobId: null,
  switchingTo: null,
  attempts: [],
  description: null,
  params: [],
  inputs: [],
  outputs: [],
  terminalEnabled: false,
  notFound: false,
  cancelState: 'idle',
  cancelError: null,
  retryState: 'idle',
  retryReopens: 0,
  retryError: null,
  pauseRequest: null,
  pauseRefused: false,
  pauseError: null,
  releasingAttempt: null,
  releaseError: null,
};

export const JobCardStore = signalStore(
  withState(initialState),
  withRequestStatus(),
  withComputed((store, jobs = inject(JobsStore), clock = inject(Clock)) => {
    const now = toSignal(clock.now$, { initialValue: clock.now() });
    const job = computed((): Job | undefined => {
      const id = store.jobId();
      return id === null ? undefined : jobs.entityMap()[id];
    });
    return {
      job,
      isTerminal: computed(() => {
        const current = job();
        return current !== undefined && isTerminal(current.status);
      }),
      mismatch: computed(() => mismatchedAttempt(job(), store.attempts())),
      pausedUntil: computed(() => pausedUntil(job(), store.attempts())),
      heldUntil: computed(() => heldUntil(job(), store.attempts(), now())),
    };
  }),
  withComputed((store) => ({
    switching: computed(() => store.switchingTo() !== null),
    canCancel: computed(
      () =>
        store.job() !== undefined &&
        !store.isTerminal() &&
        store.cancelState() === 'idle' &&
        store.switchingTo() === null,
    ),
    terminalAvailable: computed(
      () =>
        store.terminalEnabled() &&
        (store.job()?.status === 'running' || store.heldUntil() !== null) &&
        store.switchingTo() === null,
    ),
    pausable: computed(
      () => store.job()?.status === 'running' && !store.pausedUntil() && !store.switchingTo(),
    ),
    pausePending: computed(
      () =>
        store.pauseRequest() !== null &&
        (store.pauseRequest() === 'pause') === (store.pausedUntil() === null),
    ),
    holdRefused: computed(() => {
      const last = store.attempts().at(-1);
      return (
        store.isTerminal() &&
        last?.attempt === store.job()?.currentAttempt &&
        last?.sandboxHoldRefused === true
      );
    }),
    releasePending: computed(
      () =>
        store.releasingAttempt() !== null &&
        store.releasingAttempt() === store.job()?.currentAttempt,
    ),
    cancelPending: computed(() => store.cancelState() === 'requested' && !store.isTerminal()),
    retryVisible: computed(() => {
      const job = store.job();
      return job !== undefined && isRetryable(job.status);
    }),
  })),
  withComputed((store) => {
    const sameRound = computed(
      () => store.retryState() !== 'idle' && store.job()?.reopens === store.retryReopens(),
    );
    return {
      retryPending: computed(
        () =>
          sameRound() &&
          (store.retryState() === 'requesting' || store.retryState() === 'requested'),
      ),
      retryConflict: computed(() => sameRound() && store.retryState() === 'conflict'),
    };
  }),
  withComputed((store) => ({
    canRetry: computed(
      () => store.retryVisible() && !store.retryPending() && store.switchingTo() === null,
    ),
  })),
  withProps(() => ({
    _cancels: new Subject<void>(),
    _retries: new Subject<RetryRequest>(),
    _releases: new Subject<void>(),
    _pauses: new Subject<PauseRequest>(),
    _terminals: inject(TerminalWindows),
  })),
  withMethods((store, api = inject(Api), jobs = inject(JobsStore), events = inject(JobEvents)) => {
    const refreshes = new Subject<void>();
    const retries = new Subject<void>();
    const noop = (): void => undefined;
    let release = noop;
    let releasePending = noop;

    const enter = (id: string): void => {
      if (store.switchingTo() !== id) {
        return;
      }
      release();
      release = releasePending;
      releasePending = noop;
      patchState(store, { ...initialState, jobId: id });
    };

    const apply = (id: string, response: JobHttpResponse): void => {
      enter(id);
      if (store.jobId() !== id) {
        return;
      }
      const { attempts, description, inputs, outputs, params, terminalEnabled, ...job } = response;
      const paramViews = jobParamViews(params);
      jobs.upsert([job]);
      const inputViews = jobInputViews(inputs);
      const outputViews = jobOutputViews(outputs);
      patchState(
        store,
        {
          attempts: mergeAttempts(store.attempts(), attempts ?? []),
          description: description ?? null,
          terminalEnabled: terminalEnabled ?? false,
          ...(sameParams(store.params(), paramViews) ? {} : { params: paramViews }),
          ...(sameInputs(store.inputs(), inputViews) ? {} : { inputs: inputViews }),
          ...(sameOutputs(store.outputs(), outputViews) ? {} : { outputs: outputViews }),
        },
        setLoaded(),
      );
      const cached = jobs.byId(id);
      if (cached !== undefined && isAhead(progressOf(cached), progressOf(job))) {
        refreshes.next();
      }
    };

    const fetch = (id: string, foreground: boolean): Observable<JobHttpResponse> =>
      api.invoke(getJob, { jobId: id }, foreground ? SHOWS_OWN_ERRORS : BACKGROUND_REQUEST).pipe(
        tap((response) => {
          apply(id, response);
        }),
      );

    const load = (id: string): Observable<unknown> => {
      if (store.switchingTo() !== id) {
        patchState(store, setLoading());
      }
      return fetch(id, true).pipe(
        catchError((error: unknown) => {
          enter(id);
          if (store.jobId() !== id) {
            return EMPTY;
          }
          if (error instanceof ApiError && error.status === NOT_FOUND) {
            patchState(store, { notFound: true }, setLoaded());
          } else {
            patchState(store, setError(error));
          }
          return EMPTY;
        }),
      );
    };

    const live = (id: string): Observable<unknown> =>
      merge(
        events.updates$.pipe(filter((updates) => updates.some((update) => update.jobId === id))),
        events.opened$,
        refreshes,
        store._terminals.started$.pipe(
          filter((jobId) => jobId === id),
          delay(ATTEMPTS_REFRESH_MS),
        ),
      ).pipe(
        filter(() => store.jobId() === id && store.isLoaded() && !store.notFound()),
        throttleTime(ATTEMPTS_REFRESH_MS, asyncScheduler, { leading: true, trailing: true }),
        switchMap(() => fetch(id, false).pipe(catchError(() => EMPTY))),
      );

    return {
      show: rxMethod<string>(
        pipe(
          filter((id) => id !== (store.switchingTo() ?? store.jobId())),
          tap((id) => {
            releasePending();
            releasePending = noop;
            if (id === store.jobId()) {
              patchState(store, { switchingTo: null });
              return;
            }
            const retained = jobs.retain([id]);
            if (store.jobId() === null || !store.isLoaded() || store.notFound()) {
              release();
              release = retained;
              patchState(store, { ...initialState, jobId: id });
            } else {
              releasePending = retained;
              patchState(store, { switchingTo: id });
            }
          }),
          switchMap((id) =>
            merge(
              retries.pipe(
                startWith(undefined),
                switchMap(() => load(id)),
              ),
              live(id),
            ),
          ),
        ),
      ),
      retry(): void {
        retries.next();
      },
      cancel(): void {
        store._cancels.next();
      },
      _handleCancels: rxMethod<unknown>(
        mergeMap(() => {
          const id = store.jobId();
          if (id === null || !store.canCancel()) {
            return EMPTY;
          }
          patchState(store, { cancelState: 'requesting', cancelError: null });
          return api.invoke(cancelJob, { jobId: id }, SHOWS_OWN_ERRORS).pipe(
            tap(() => {
              if (store.jobId() === id) {
                patchState(store, { cancelState: 'requested' });
              }
            }),
            catchError((error: unknown) => {
              if (store.jobId() !== id) {
                return EMPTY;
              }
              if (error instanceof ApiError && error.status === CONFLICT) {
                patchState(store, { cancelState: 'too-late' });
                refreshes.next();
              } else {
                patchState(store, {
                  cancelState: 'idle',
                  cancelError: toUserError(error),
                });
              }
              return EMPTY;
            }),
          );
        }),
      ),
      pause(): void {
        store._pauses.next('pause');
      },
      resume(): void {
        store._pauses.next('resume');
      },
      _handlePauses: rxMethod<PauseRequest>(
        pipe(
          filter(() => store.job()?.status === 'running' && !store.pausePending()),
          switchMap((pauseRequest) => {
            const id = store.jobId();
            if (id === null) {
              return EMPTY;
            }
            patchState(store, { pauseRequest, pauseRefused: false, pauseError: null });
            const send = pauseRequest === 'pause' ? pauseJob : resumeJob;
            return api.invoke(send, { jobId: id }, SHOWS_OWN_ERRORS).pipe(
              switchMap(() => timer(PAUSE_ANSWER_MS)),
              tap(() => {
                if (store.jobId() === id) {
                  patchState(store, { pauseRequest: null });
                }
              }),
              catchError((error: unknown) => {
                if (store.jobId() !== id) {
                  return EMPTY;
                }
                const pauseRefused = error instanceof ApiError && error.status === CONFLICT;
                patchState(store, {
                  pauseRequest: null,
                  pauseRefused,
                  pauseError: pauseRefused ? null : toUserError(error),
                });
                if (pauseRefused) {
                  refreshes.next();
                }
                return EMPTY;
              }),
            );
          }),
        ),
      ),
      releaseSandbox(): void {
        store._releases.next();
      },
      _handleReleases: rxMethod<unknown>(
        mergeMap(() => {
          const job = store.job();
          if (job === undefined || store.heldUntil() === null || store.releasePending()) {
            return EMPTY;
          }
          const id = job.id;
          patchState(store, { releasingAttempt: job.currentAttempt, releaseError: null });
          return api.invoke(releaseJobSandbox, { jobId: id }, SHOWS_OWN_ERRORS).pipe(
            catchError((error: unknown) => {
              if (store.jobId() !== id) {
                return EMPTY;
              }
              const gone = error instanceof ApiError && error.status === CONFLICT;
              patchState(store, {
                releasingAttempt: null,
                releaseError: gone ? null : toUserError(error),
              });
              if (gone) {
                refreshes.next();
              }
              return EMPTY;
            }),
          );
        }),
      ),
      retryJob(downstream: RetryDownstream | null): void {
        store._retries.next({ downstream });
      },
      _handleRetries: rxMethod<RetryRequest>(
        mergeMap(({ downstream }) => {
          const job = store.job();
          if (job === undefined || !store.canRetry()) {
            return EMPTY;
          }
          const id = job.id;
          patchState(store, {
            retryState: 'requesting',
            retryReopens: job.reopens,
            retryError: null,
          });
          return api
            .invoke(
              retryJob,
              { jobId: id, body: { attempt: job.currentAttempt, downstream } },
              SHOWS_OWN_ERRORS,
            )
            .pipe(
              tap(() => {
                if (store.jobId() === id) {
                  patchState(store, { retryState: 'requested' });
                }
              }),
              catchError((error: unknown) => {
                if (store.jobId() !== id) {
                  return EMPTY;
                }
                if (error instanceof ApiError && error.status === CONFLICT) {
                  patchState(store, { retryState: 'conflict' });
                  refreshes.next();
                } else {
                  patchState(store, { retryState: 'idle', retryError: toUserError(error) });
                }
                return EMPTY;
              }),
            );
        }),
      ),
      _release(): void {
        release();
        releasePending();
        release = noop;
        releasePending = noop;
      },
    };
  }),
  withHooks({
    onInit(store) {
      store._handleCancels(store._cancels);
      store._handleReleases(store._releases);
      store._handlePauses(store._pauses);
      store._handleRetries(store._retries);
    },
    onDestroy(store) {
      store._release();
    },
  }),
);
