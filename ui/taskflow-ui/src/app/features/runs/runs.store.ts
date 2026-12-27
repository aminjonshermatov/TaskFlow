import { computed, inject } from '@angular/core';
import { Api } from '@core/api/generated/api';
import { listRuns } from '@core/api/generated/fn/runs/list-runs';
import { toUserError } from '@core/http/api-error';
import { BACKGROUND_REQUEST, SHOWS_OWN_ERRORS } from '@core/http/request-options';
import { JobEvents } from '@entities/job/data/job-events';
import type { RunSummary } from '@entities/run/model/run';
import type { UserError } from '@shared/ui/error-text';
import {
  patchState,
  signalStore,
  withComputed,
  withHooks,
  withMethods,
  withState,
} from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import { EMPTY, catchError, map, merge, pipe, switchMap, tap } from 'rxjs';

export const RUNS_PAGE_SIZE = 50;

interface RunsState {
  readonly items: readonly RunSummary[];
  readonly cursors: readonly (string | null)[];
  readonly nextAfter: string | null;
  readonly loaded: boolean;
  readonly error: UserError | null;
}

interface PageRequest {
  readonly after: string | null;
  readonly foreground: boolean;
}

export const RunsStore = signalStore(
  withState<RunsState>({ items: [], cursors: [null], nextAfter: null, loaded: false, error: null }),
  withComputed(({ cursors, nextAfter }) => ({
    page: computed(() => cursors().length),
    hasPrevious: computed(() => cursors().length > 1),
    hasNext: computed(() => nextAfter() !== null),
  })),
  withMethods((store) => {
    const api = inject(Api);
    let foregroundPending = false;
    const load = rxMethod<PageRequest>(
      pipe(
        map((request) => {
          foregroundPending ||= request.foreground;
          return { ...request, foreground: foregroundPending };
        }),
        switchMap(({ after, foreground }) =>
          api
            .invoke(
              listRuns,
              { limit: RUNS_PAGE_SIZE, ...(after === null ? {} : { after }) },
              foreground ? SHOWS_OWN_ERRORS : BACKGROUND_REQUEST,
            )
            .pipe(
              tap((page) => {
                foregroundPending = false;
                patchState(store, {
                  items: page.items,
                  nextAfter: page.nextAfter ?? null,
                  loaded: true,
                  error: null,
                });
              }),
              catchError((error: unknown) => {
                foregroundPending = false;
                if (foreground) {
                  patchState(store, { error: toUserError(error), loaded: true });
                }
                return EMPTY;
              }),
            ),
        ),
      ),
    );
    const current = (): string | null => store.cursors().at(-1) ?? null;
    return {
      _load: load,
      _current: current,
      next(): void {
        const after = store.nextAfter();
        if (after !== null) {
          patchState(store, { cursors: [...store.cursors(), after] });
          load({ after, foreground: true });
        }
      },
      previous(): void {
        if (store.cursors().length > 1) {
          const cursors = store.cursors().slice(0, -1);
          patchState(store, { cursors });
          load({ after: cursors.at(-1) ?? null, foreground: true });
        }
      },
      first(): void {
        patchState(store, { cursors: [null] });
        load({ after: null, foreground: true });
      },
    };
  }),
  withHooks({
    onInit(store) {
      const events = inject(JobEvents);
      store._load({ after: null, foreground: true });
      store._load(
        merge(events.opened$, events.runUpdates$).pipe(
          map(() => ({ after: store._current(), foreground: false })),
        ),
      );
    },
  }),
);
