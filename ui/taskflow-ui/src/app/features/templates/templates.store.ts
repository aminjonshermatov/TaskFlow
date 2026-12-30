import { inject } from '@angular/core';
import { Api } from '@core/api/generated/api';
import { listTemplates } from '@core/api/generated/fn/templates/list-templates';
import { toUserError } from '@core/http/api-error';
import { SHOWS_OWN_ERRORS } from '@core/http/request-options';
import type { TemplateSummary } from '@entities/template/model/template';
import type { UserError } from '@shared/ui/error-text';
import { patchState, signalStore, withHooks, withMethods, withState } from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import {
  EMPTY,
  catchError,
  debounce,
  distinctUntilChanged,
  map,
  of,
  pipe,
  switchMap,
  tap,
  timer,
} from 'rxjs';

export const TEMPLATES_PAGE_SIZE = 50;
export const SEARCH_DEBOUNCE_MS = 250;

interface TemplatesState {
  readonly q: string;
  readonly archived: boolean;
  readonly items: readonly TemplateSummary[];
  readonly nextAfter: string | null;
  readonly loaded: boolean;
  readonly loadingMore: boolean;
  readonly error: UserError | null;
}

export const TemplatesStore = signalStore(
  withState<TemplatesState>({
    q: '',
    archived: false,
    items: [],
    nextAfter: null,
    loaded: false,
    loadingMore: false,
    error: null,
  }),
  withMethods((store) => {
    const api = inject(Api);
    const search = rxMethod<{
      readonly q: string;
      readonly archived: boolean;
      readonly now: boolean;
    }>(
      pipe(
        debounce(({ now }) => (now ? of(null) : timer(SEARCH_DEBOUNCE_MS))),
        map(({ q, archived }) => ({ q, archived })),
        distinctUntilChanged((a, b) => a.q === b.q && a.archived === b.archived),
        switchMap(({ q, archived }) =>
          api
            .invoke(
              listTemplates,
              { q: q === '' ? undefined : q, archived, limit: TEMPLATES_PAGE_SIZE },
              SHOWS_OWN_ERRORS,
            )
            .pipe(
              tap((page) => {
                patchState(store, {
                  items: page.items,
                  nextAfter: page.nextAfter ?? null,
                  loaded: true,
                  error: null,
                });
              }),
              catchError((error: unknown) => {
                patchState(store, { loaded: true, error: toUserError(error) });
                return EMPTY;
              }),
            ),
        ),
      ),
    );
    return {
      setQuery(q: string): void {
        patchState(store, { q });
        search({ q: q.trim(), archived: store.archived(), now: false });
      },
      showArchived(archived: boolean): void {
        patchState(store, { archived });
        search({ q: store.q().trim(), archived, now: true });
      },
      _start(): void {
        search({ q: store.q().trim(), archived: store.archived(), now: true });
      },
      loadMore(): void {
        const after = store.nextAfter();
        if (after === null || store.loadingMore()) {
          return;
        }
        patchState(store, { loadingMore: true });
        const q = store.q().trim();
        api
          .invoke(
            listTemplates,
            {
              q: q === '' ? undefined : q,
              archived: store.archived(),
              limit: TEMPLATES_PAGE_SIZE,
              after,
            },
            SHOWS_OWN_ERRORS,
          )
          .subscribe({
            next: (page) => {
              const known = new Set(store.items().map((item) => item.id));
              patchState(store, {
                items: [...store.items(), ...page.items.filter((item) => !known.has(item.id))],
                nextAfter: page.nextAfter ?? null,
                loadingMore: false,
              });
            },
            error: (error: unknown) => {
              patchState(store, { loadingMore: false, error: toUserError(error) });
            },
          });
      },
    };
  }),
  withHooks({
    onInit(store) {
      store._start();
    },
  }),
);
