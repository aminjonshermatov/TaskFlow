import { inject } from '@angular/core';
import { Api } from '@core/api/generated/api';
import { deleteTrigger } from '@core/api/generated/fn/triggers/delete-trigger';
import { getTrigger } from '@core/api/generated/fn/triggers/get-trigger';
import { listTriggerFires } from '@core/api/generated/fn/triggers/list-trigger-fires';
import { pauseTrigger } from '@core/api/generated/fn/triggers/pause-trigger';
import { resumeTrigger } from '@core/api/generated/fn/triggers/resume-trigger';
import { PageVisibility } from '@core/browser/page-visibility';
import { ApiError, toUserError } from '@core/http/api-error';
import { BACKGROUND_REQUEST, SHOWS_OWN_ERRORS } from '@core/http/request-options';
import { type Trigger, type TriggerFire, keepTrigger } from '@entities/trigger/model/trigger';
import type { UserError } from '@shared/ui/error-text';
import { patchState, signalStore, withMethods, withState } from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import {
  EMPTY,
  type Observable,
  catchError,
  combineLatest,
  defer,
  exhaustMap,
  filter,
  forkJoin,
  map,
  pipe,
  switchMap,
  takeWhile,
  tap,
  timer,
} from 'rxjs';

export const SCHEDULE_POLL_MS = 10_000;
export const FIRES_PAGE_SIZE = 50;

interface ScheduleState {
  readonly id: string | null;
  readonly trigger: Trigger | null;
  readonly fires: readonly TriggerFire[];
  readonly nextAfter: string | null;
  readonly notFound: boolean;
  readonly error: UserError | null;
  readonly actionError: UserError | null;
  readonly busy: boolean;
  readonly loadingMore: boolean;
}

const initial: ScheduleState = {
  id: null,
  trigger: null,
  fires: [],
  nextAfter: null,
  notFound: false,
  error: null,
  actionError: null,
  busy: false,
  loadingMore: false,
};

export const ScheduleStore = signalStore(
  withState(initial),
  withMethods((store) => {
    const api = inject(Api);
    const visibility = inject(PageVisibility);
    const NOT_FOUND = 404;

    let generation = 0;
    const load = (id: string, foreground: boolean): Observable<unknown> =>
      defer(() => {
        const startedAt = generation;
        return forkJoin([
          api.invoke(
            getTrigger,
            { triggerId: id },
            foreground ? SHOWS_OWN_ERRORS : BACKGROUND_REQUEST,
          ),
          api.invoke(
            listTriggerFires,
            { triggerId: id, limit: FIRES_PAGE_SIZE },
            foreground ? SHOWS_OWN_ERRORS : BACKGROUND_REQUEST,
          ),
        ]).pipe(filter(() => startedAt === generation && store.id() === id));
      }).pipe(
        tap(([trigger, page]) => {
          const first = store.trigger() === null;
          const known = new Set(store.fires().map((fire) => fire.id));
          const fresh = page.items.filter((fire) => !known.has(fire.id));
          patchState(store, {
            trigger: keepTrigger(store.trigger(), trigger),
            fires: first
              ? page.items
              : fresh.length === 0
                ? store.fires()
                : [...fresh, ...store.fires()],
            nextAfter: first ? (page.nextAfter ?? null) : store.nextAfter(),
            error: null,
          });
        }),
        catchError((error: unknown) => {
          if (foreground && store.id() === id) {
            patchState(
              store,
              error instanceof ApiError && error.status === NOT_FOUND
                ? { notFound: true }
                : { error: toUserError(error) },
            );
          }
          return EMPTY;
        }),
      );

    const act = (request: Observable<Trigger | null>, after?: () => void): void => {
      generation++;
      patchState(store, { busy: true, actionError: null });
      request.subscribe({
        next: (trigger) => {
          generation++;
          patchState(store, { busy: false, ...(trigger === null ? {} : { trigger }) });
          after?.();
        },
        error: (error: unknown) => {
          generation++;
          patchState(store, { busy: false, actionError: toUserError(error) });
        },
      });
    };

    return {
      show: rxMethod<string>(
        pipe(
          tap((id) => {
            patchState(store, { ...initial, id });
          }),
          switchMap((id) =>
            combineLatest([visibility.visible$, timer(0, SCHEDULE_POLL_MS)]).pipe(
              takeWhile(() => !store.notFound()),
              exhaustMap(([visible], index) =>
                visible ? load(id, index === 0 && store.trigger() === null) : EMPTY,
              ),
            ),
          ),
        ),
      ),
      loadMore(): void {
        const id = store.id();
        const after = store.nextAfter();
        if (id === null || after === null || store.loadingMore()) {
          return;
        }
        patchState(store, { loadingMore: true });
        api
          .invoke(
            listTriggerFires,
            { triggerId: id, limit: FIRES_PAGE_SIZE, after },
            SHOWS_OWN_ERRORS,
          )
          .subscribe({
            next: (page) => {
              const known = new Set(store.fires().map((fire) => fire.id));
              patchState(store, {
                fires: [...store.fires(), ...page.items.filter((fire) => !known.has(fire.id))],
                nextAfter: page.nextAfter ?? null,
                loadingMore: false,
              });
            },
            error: (error: unknown) => {
              patchState(store, { actionError: toUserError(error), loadingMore: false });
            },
          });
      },
      setPaused(paused: boolean): void {
        const id = store.id();
        if (id !== null && !store.busy()) {
          act(
            api.invoke(paused ? pauseTrigger : resumeTrigger, { triggerId: id }, SHOWS_OWN_ERRORS),
          );
        }
      },
      remove(after: () => void): void {
        const id = store.id();
        if (id !== null && !store.busy()) {
          act(
            api.invoke(deleteTrigger, { triggerId: id }, SHOWS_OWN_ERRORS).pipe(map(() => null)),
            after,
          );
        }
      },
    };
  }),
);
