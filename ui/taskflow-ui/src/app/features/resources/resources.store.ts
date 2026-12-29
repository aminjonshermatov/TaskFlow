import { computed, inject } from '@angular/core';
import { Api } from '@core/api/generated/api';
import { deleteResource } from '@core/api/generated/fn/resources/delete-resource';
import { listResources } from '@core/api/generated/fn/resources/list-resources';
import { toUserError } from '@core/http/api-error';
import { BACKGROUND_REQUEST, SHOWS_OWN_ERRORS } from '@core/http/request-options';
import { JobEvents } from '@entities/job/data/job-events';
import { isTerminal } from '@entities/job/model/job';
import type { Resource, ResourceCreatorFilter } from '@entities/resource/model/resource';
import type { UserError } from '@shared/ui/error-text';
import { UploadsStore } from './uploads.store';
import {
  patchState,
  signalStore,
  withComputed,
  withHooks,
  withMethods,
  withState,
} from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import { EMPTY, catchError, debounceTime, filter, map, merge, pipe, switchMap, tap } from 'rxjs';

export const RESOURCES_PAGE_SIZE = 50;
export const RESOURCES_RELOAD_DEBOUNCE_MS = 1_000;
export const RESOURCES_SEARCH_DEBOUNCE_MS = 300;

interface ResourcesState {
  readonly items: readonly Resource[];
  readonly cursors: readonly (string | null)[];
  readonly nextAfter: string | null;
  readonly loaded: boolean;
  readonly error: UserError | null;
  readonly actionError: UserError | null;
  readonly q: string;
  readonly createdBy: ResourceCreatorFilter;
  readonly deleting: readonly string[];
}

interface PageRequest {
  readonly after: string | null;
  readonly foreground: boolean;
}

export const ResourcesStore = signalStore(
  withState<ResourcesState>({
    items: [],
    cursors: [null],
    nextAfter: null,
    loaded: false,
    error: null,
    actionError: null,
    q: '',
    createdBy: 'all',
    deleting: [],
  }),
  withComputed(({ cursors, nextAfter }) => ({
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
        switchMap(({ after, foreground }) => {
          const q = store.q().trim();
          const createdBy = store.createdBy();
          return api
            .invoke(
              listResources,
              {
                limit: RESOURCES_PAGE_SIZE,
                ...(after === null ? {} : { after }),
                ...(q === '' ? {} : { q }),
                ...(createdBy === 'all' ? {} : { createdBy }),
              },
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
            );
        }),
      ),
    );
    const current = (): string | null => store.cursors().at(-1) ?? null;
    const restart = (): void => {
      patchState(store, { cursors: [null] });
      load({ after: null, foreground: true });
    };
    const setQuery = (q: string): void => {
      if (q !== store.q()) {
        patchState(store, { q });
        restart();
      }
    };
    return {
      _load: load,
      _current: current,
      setQuery,
      search: rxMethod<string>(pipe(debounceTime(RESOURCES_SEARCH_DEBOUNCE_MS), tap(setQuery))),
      setCreatedBy(createdBy: ResourceCreatorFilter): void {
        if (createdBy !== store.createdBy()) {
          patchState(store, { createdBy });
          restart();
        }
      },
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
      first: restart,
      reload(): void {
        load({ after: current(), foreground: false });
      },
      dismissActionError(): void {
        patchState(store, { actionError: null });
      },
      remove(id: string): void {
        if (store.deleting().includes(id)) {
          return;
        }
        patchState(store, { deleting: [...store.deleting(), id], actionError: null });
        const done = (): void => {
          patchState(store, { deleting: store.deleting().filter((other) => other !== id) });
        };
        api.invoke(deleteResource, { resourceId: id }, SHOWS_OWN_ERRORS).subscribe({
          next: () => {
            done();
            patchState(store, { items: store.items().filter((item) => item.id !== id) });
            load({ after: current(), foreground: false });
          },
          error: (error: unknown) => {
            done();
            patchState(store, { actionError: toUserError(error) });
          },
        });
      },
    };
  }),
  withHooks({
    onInit(store) {
      const events = inject(JobEvents);
      const uploads = inject(UploadsStore);
      store._load({ after: null, foreground: true });
      store._load(
        merge(
          events.opened$,
          uploads.uploaded$,
          events.updates$.pipe(
            filter((updates) => updates.some((update) => isTerminal(update.status))),
            debounceTime(RESOURCES_RELOAD_DEBOUNCE_MS),
          ),
        ).pipe(map(() => ({ after: store._current(), foreground: false }))),
      );
    },
  }),
);
