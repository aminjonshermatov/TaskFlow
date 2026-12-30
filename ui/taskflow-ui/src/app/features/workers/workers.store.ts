import { computed, inject } from '@angular/core';
import { Api } from '@core/api/generated/api';
import { listWorkers } from '@core/api/generated/fn/workers/list-workers';
import type { WorkerHttpResponse } from '@core/api/generated/models/worker-http-response';
import { PageVisibility } from '@core/browser/page-visibility';
import { APP_CONFIG } from '@core/config/app-config';
import { BACKGROUND_REQUEST } from '@core/http/request-options';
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
  withState,
} from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import { EMPTY, Subject, catchError, exhaustMap, merge, pipe, switchMap, tap, timer } from 'rxjs';

export type JobWorker = WorkerHttpResponse;

interface WorkersState {
  readonly workers: readonly JobWorker[];
}

function sameWorker(a: JobWorker, b: JobWorker): boolean {
  return (
    a.host === b.host &&
    a.slots === b.slots &&
    a.lastSeenAt === b.lastSeenAt &&
    sameWorkerLimits(a.limits, b.limits) &&
    a.runningJobIds.length === b.runningJobIds.length &&
    a.runningJobIds.every((jobId, index) => jobId === b.runningJobIds[index])
  );
}

function sameWorkerLimits(a: JobWorker['limits'], b: JobWorker['limits']): boolean {
  if (a === null || b === null) {
    return a === b;
  }
  return (
    a.defaultMemoryMiB === b.defaultMemoryMiB &&
    a.maxMemoryMiB === b.maxMemoryMiB &&
    a.defaultCpuMillis === b.defaultCpuMillis &&
    a.maxCpuMillis === b.maxCpuMillis
  );
}

export function reconcileWorkers(
  previous: readonly JobWorker[],
  next: readonly JobWorker[],
): readonly JobWorker[] {
  const byId = new Map(previous.map((worker) => [worker.id, worker]));
  let changed = previous.length !== next.length;
  const reconciled = next.map((worker, index) => {
    const old = byId.get(worker.id);
    if (old === undefined || !sameWorker(old, worker)) {
      changed = true;
      return worker;
    }
    if (previous[index] !== old) {
      changed = true;
    }
    return old;
  });
  return changed ? reconciled : previous;
}

export const WorkersStore = signalStore(
  withState<WorkersState>({ workers: [] }),
  withRequestStatus(),
  withComputed(({ workers }) => ({
    showHost: computed(() => workers().some((worker) => worker.host !== worker.id)),
  })),
  withMethods((store) => {
    const api = inject(Api);
    const intervalMs = inject(APP_CONFIG).workersPollIntervalMs;
    const refreshes = new Subject<void>();

    const load = () =>
      api.invoke(listWorkers, undefined, BACKGROUND_REQUEST).pipe(
        tap((workers) => {
          patchState(store, { workers: reconcileWorkers(store.workers(), workers) }, setLoaded());
        }),
        catchError((error: unknown) => {
          patchState(store, setError(error));
          return EMPTY;
        }),
      );

    return {
      refresh(): void {
        refreshes.next();
      },
      pollWhileVisible: rxMethod<boolean>(
        pipe(
          switchMap((visible) =>
            visible
              ? merge(timer(0, intervalMs), refreshes).pipe(
                  tap(() => {
                    if (store.requestStatus() === 'idle') {
                      patchState(store, setLoading());
                    }
                  }),
                  exhaustMap(load),
                )
              : EMPTY,
          ),
        ),
      ),
    };
  }),
  withHooks({
    onInit(store) {
      store.pollWhileVisible(inject(PageVisibility).visible$);
    },
  }),
);
