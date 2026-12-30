import { inject } from '@angular/core';
import { Api } from '@core/api/generated/api';
import { listTriggers } from '@core/api/generated/fn/triggers/list-triggers';
import { pauseTrigger } from '@core/api/generated/fn/triggers/pause-trigger';
import { resumeTrigger } from '@core/api/generated/fn/triggers/resume-trigger';
import { PageVisibility } from '@core/browser/page-visibility';
import { toUserError } from '@core/http/api-error';
import { BACKGROUND_REQUEST, SHOWS_OWN_ERRORS } from '@core/http/request-options';
import { type Trigger, reconcileTriggers } from '@entities/trigger/model/trigger';
import type { UserError } from '@shared/ui/error-text';
import { patchState, signalStore, withHooks, withMethods, withState } from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import {
  EMPTY,
  Subject,
  catchError,
  defer,
  exhaustMap,
  filter,
  merge,
  pipe,
  switchMap,
  tap,
  timer,
} from 'rxjs';

export const SCHEDULES_POLL_MS = 10_000;

interface SchedulesState {
  readonly items: readonly Trigger[];
  readonly loaded: boolean;
  readonly error: UserError | null;
  readonly actionError: UserError | null;
  readonly busy: readonly string[];
}

export const SchedulesStore = signalStore(
  withState<SchedulesState>({ items: [], loaded: false, error: null, actionError: null, busy: [] }),
  withMethods((store) => {
    const api = inject(Api);
    const refreshes = new Subject<void>();
    let generation = 0;
    const load = () =>
      defer(() => {
        const startedAt = generation;
        return api
          .invoke(listTriggers, undefined, store.loaded() ? BACKGROUND_REQUEST : SHOWS_OWN_ERRORS)
          .pipe(filter(() => startedAt === generation));
      }).pipe(
        tap((items) => {
          patchState(store, {
            items: reconcileTriggers(store.items(), items),
            loaded: true,
            error: null,
          });
        }),
        catchError((error: unknown) => {
          if (!store.loaded()) {
            patchState(store, { error: toUserError(error), loaded: true });
          }
          return EMPTY;
        }),
      );
    const replace = (trigger: Trigger): void => {
      patchState(store, {
        items: store.items().map((item) => (item.id === trigger.id ? trigger : item)),
      });
    };
    return {
      refresh(): void {
        refreshes.next();
      },
      setPaused(id: string, paused: boolean): void {
        if (store.busy().includes(id)) {
          return;
        }
        generation++;
        patchState(store, { busy: [...store.busy(), id], actionError: null });
        const done = (): void => {
          generation++;
          patchState(store, { busy: store.busy().filter((other) => other !== id) });
        };
        api
          .invoke(paused ? pauseTrigger : resumeTrigger, { triggerId: id }, SHOWS_OWN_ERRORS)
          .subscribe({
            next: (trigger) => {
              done();
              replace(trigger);
            },
            error: (error: unknown) => {
              done();
              patchState(store, { actionError: toUserError(error) });
            },
          });
      },
      _poll: rxMethod<boolean>(
        pipe(
          switchMap((visible) =>
            visible ? merge(timer(0, SCHEDULES_POLL_MS), refreshes).pipe(exhaustMap(load)) : EMPTY,
          ),
        ),
      ),
    };
  }),
  withHooks({
    onInit(store) {
      store._poll(inject(PageVisibility).visible$);
    },
  }),
);
