import { computed, inject } from '@angular/core';
import { Api } from '@core/api/generated/api';
import { cancelRun } from '@core/api/generated/fn/runs/cancel-run';
import { getRun } from '@core/api/generated/fn/runs/get-run';
import { getTemplateVersion } from '@core/api/generated/fn/templates/get-template-version';
import { toUserError } from '@core/http/api-error';
import { BACKGROUND_REQUEST, SHOWS_OWN_ERRORS } from '@core/http/request-options';
import { JobEvents } from '@entities/job/data/job-events';
import type { UserError } from '@shared/ui/error-text';
import { RunLayoutEngine } from '@entities/run/data/run-layout-engine';
import {
  type Run,
  applyRunUpdates,
  applyTaskUpdates,
  isRunFinished,
  mergeRun,
  sameMaps,
  taskNames,
  taskRules,
} from '@entities/run/model/run';
import { type RunLayout, layoutRequest } from '@entities/run/model/run-layout';
import { versionLayout } from '@entities/template/model/template';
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
  catchError,
  exhaustMap,
  filter,
  from,
  map,
  of,
  pipe,
  switchMap,
  tap,
} from 'rxjs';

type CancelState = 'idle' | 'requesting' | 'requested';

interface RunDetailsState {
  readonly runId: string | null;
  readonly run: Run | null;
  readonly error: UserError | null;
  readonly layout: RunLayout | null;
  readonly layoutError: boolean;
  readonly cancelState: CancelState;
  readonly cancelError: UserError | null;
}

const initialState: RunDetailsState = {
  runId: null,
  run: null,
  error: null,
  layout: null,
  layoutError: false,
  cancelState: 'idle',
  cancelError: null,
};

export const RunDetailsStore = signalStore(
  withState<RunDetailsState>(initialState),
  withComputed((store) => ({
    statusByJob: computed(
      () => new Map((store.run()?.tasks ?? []).map((task) => [task.jobId, task.status] as const)),
    ),
    names: computed(() => taskNames(store.run()), { equal: sameMaps }),
    rules: computed(() => taskRules(store.run()), { equal: sameMaps }),
    canCancel: computed(() => {
      const run = store.run();
      return run !== null && !isRunFinished(run.status) && store.cancelState() === 'idle';
    }),
  })),
  withProps(() => ({
    _api: inject(Api),
    _events: inject(JobEvents),
    _layouts: inject(RunLayoutEngine),
  })),
  withMethods((store) => {
    const fetch = (runId: string, foreground: boolean) =>
      store._api.invoke(getRun, { runId }, foreground ? SHOWS_OWN_ERRORS : BACKGROUND_REQUEST).pipe(
        tap((run) => {
          if (store.runId() === runId) {
            patchState(store, { run: mergeRun(store.run(), run), error: null });
          }
        }),
        catchError((error: unknown) => {
          if (foreground) {
            patchState(store, { error: toUserError(error) });
          }
          return EMPTY;
        }),
      );

    const templateLayout = (run: Run): Observable<RunLayout | null> => {
      if (run.templateId == null || run.templateVersion == null) {
        return of(null);
      }
      const jobIdByKey = new Map(run.tasks.map((task) => [task.key, task.jobId]));
      return store._api
        .invoke(
          getTemplateVersion,
          { templateId: run.templateId, version: run.templateVersion },
          BACKGROUND_REQUEST,
        )
        .pipe(
          map((version) =>
            run.tasks.every((task) => Object.hasOwn(version.layout, task.key))
              ? versionLayout(
                  {
                    definition: {
                      tasks: version.definition.tasks.filter((task) => jobIdByKey.has(task.key)),
                    },
                    layout: version.layout,
                  },
                  (key) => jobIdByKey.get(key) ?? key,
                )
              : null,
          ),
          catchError(() => of(null)),
        );
    };

    const layoutOnce = (run: Run) =>
      templateLayout(run)
        .pipe(
          switchMap((stored) =>
            stored === null ? from(store._layouts.layout(layoutRequest(run))) : of(stored),
          ),
        )
        .pipe(
          tap((layout) => {
            if (store.runId() === run.id) {
              patchState(store, { layout, layoutError: false });
            }
          }),
          catchError(() => {
            patchState(store, { layoutError: true });
            return EMPTY;
          }),
        );

    const cancels = rxMethod<unknown>(
      pipe(
        filter(() => store.canCancel()),
        exhaustMap(() => {
          const runId = store.runId();
          if (runId === null) {
            return EMPTY;
          }
          patchState(store, { cancelState: 'requesting', cancelError: null });
          return store._api.invoke(cancelRun, { runId }, SHOWS_OWN_ERRORS).pipe(
            tap(() => {
              patchState(store, { cancelState: 'requested' });
            }),
            catchError((error: unknown) => {
              patchState(store, { cancelState: 'idle', cancelError: toUserError(error) });
              return EMPTY;
            }),
          );
        }),
      ),
    );

    return {
      show: rxMethod<string>(
        pipe(
          tap((runId) => {
            patchState(store, { ...initialState, runId });
          }),
          switchMap((runId) =>
            fetch(runId, true).pipe(
              switchMap(() => {
                const run = store.run();
                return run === null ? EMPTY : layoutOnce(run);
              }),
            ),
          ),
        ),
      ),
      cancel(): void {
        cancels(null);
      },
      _refetch: rxMethod<unknown>(
        pipe(
          switchMap(() => {
            const runId = store.runId();
            return runId === null ? EMPTY : fetch(runId, false);
          }),
        ),
      ),
      _applyTasks(updates: Parameters<typeof applyTaskUpdates>[1]): void {
        const run = store.run();
        if (run !== null) {
          const next = applyTaskUpdates(run, updates);
          if (next !== run) {
            patchState(store, { run: next });
          }
        }
      },
      _applyRuns(updates: Parameters<typeof applyRunUpdates>[1]): void {
        const run = store.run();
        if (run !== null) {
          const next = applyRunUpdates(run, updates);
          if (next !== run) {
            patchState(store, { run: next });
            if (isRunFinished(next.status)) {
              this._refetch(null);
            }
          }
        }
      },
    };
  }),
  withHooks({
    onInit(store) {
      store._refetch(store._events.opened$);
      rxMethod<Parameters<typeof applyTaskUpdates>[1]>(
        tap((updates) => {
          store._applyTasks(updates);
        }),
      )(store._events.updates$);
      rxMethod<Parameters<typeof applyRunUpdates>[1]>(
        tap((updates) => {
          store._applyRuns(updates);
        }),
      )(store._events.runUpdates$);
    },
  }),
);
