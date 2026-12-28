import { Location } from '@angular/common';
import { computed, inject } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { PageVisibility } from '@core/browser/page-visibility';
import { Api } from '@core/api/generated/api';
import { SHOWS_OWN_ERRORS } from '@core/http/request-options';
import { listJobs } from '@core/api/generated/fn/jobs/list-jobs';
import {
  setError,
  setLoaded,
  setLoading,
  withRequestStatus,
} from '@core/store/with-request-status';
import { JobEvents } from '@entities/job/data/job-events';
import { JobsStore } from '@entities/job/data/jobs.store';
import { type JobStatus, type JobUpdate, isTerminal } from '@entities/job/model/job';
import {
  patchState,
  signalStore,
  withComputed,
  withHooks,
  withMethods,
  withState,
} from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import {
  EMPTY,
  type Observable,
  Subject,
  catchError,
  debounceTime,
  defer,
  map,
  pipe,
  skip,
  startWith,
  switchMap,
  tap,
  timer,
} from 'rxjs';
import { addTag, removeTag } from '@entities/job/model/job-tags';
import {
  DEFAULT_QUERY,
  type JobListFilter,
  type JobListQuery,
  NO_FILTER,
  type PageSize,
  cursorsFrom,
  matchesFilter,
  parseJobListQuery,
  sortStatuses,
  toQueryParams,
} from './job-list-query';

export const RELOAD_DEBOUNCE_MS = 300;
export const RELOAD_AFTER_HIDDEN_MS = 60_000;
export const SEARCH_DEBOUNCE_MS = 300;

interface JobListState {
  readonly query: JobListQuery;
  readonly cursors: readonly (string | null)[];
  readonly ids: readonly string[];
  readonly nextAfter: string | null;
  readonly newOnFirstPage: readonly string[];
}

const initialState: JobListState = {
  query: DEFAULT_QUERY,
  cursors: [],
  ids: [],
  nextAfter: null,
  newOnFirstPage: [],
};

export const JobListStore = signalStore(
  withState(initialState),
  withRequestStatus(),
  withComputed(({ query, cursors, ids, newOnFirstPage }) => {
    const rangeStart = computed(() => {
      if (query().after === null) {
        return 1;
      }
      return cursors().length > 0 ? cursors().length * query().limit + 1 : null;
    });
    return {
      isFirstPage: computed(() => query().after === null),
      rangeStart,
      rangeEnd: computed(() => {
        const start = rangeStart();
        return start === null ? null : start + ids().length - 1;
      }),
      range: computed((): { readonly start: number; readonly end: number } | null => {
        const start = rangeStart();
        return start === null || ids().length === 0
          ? null
          : { start, end: start + ids().length - 1 };
      }),
      newCount: computed(() => newOnFirstPage().length),
    };
  }),
  withComputed(({ query, ids }) => {
    const jobs = inject(JobsStore);
    return {
      staleCount: computed(() => {
        const statuses = query().statuses;
        const entities = jobs.entityMap();
        return ids().filter((id) => {
          const job = entities[id];
          return (
            job !== undefined && !isTerminal(job.status) && !matchesFilter(statuses, job.status)
          );
        }).length;
      }),
    };
  }),
  withMethods((store) => {
    const api = inject(Api);
    const jobs = inject(JobsStore);
    const router = inject(Router);
    const route = inject(ActivatedRoute);
    const location = inject(Location);
    const reloads = new Subject<void>();
    let releaseRows: () => void = () => undefined;
    let loadStarted = false;

    const navigate = (query: JobListQuery, cursors: readonly (string | null)[]): void => {
      void router.navigate([], {
        relativeTo: route,
        queryParams: toQueryParams(query),
        state: { cursors },
      });
    };

    const load = (query: JobListQuery) =>
      defer(() => {
        loadStarted = true;
        patchState(store, setLoading());
        return api.invoke(
          listJobs,
          {
            status: query.statuses.length === 0 ? undefined : [...query.statuses],
            q: query.q === '' ? undefined : query.q,
            tag: query.tags.length === 0 ? undefined : [...query.tags],
            createdFrom: query.createdFrom ?? undefined,
            createdTo: query.createdTo ?? undefined,
            standalone: query.withTasks ? undefined : true,
            limit: query.limit,
            after: query.after ?? undefined,
          },
          SHOWS_OWN_ERRORS,
        );
      }).pipe(
        tap((page) => {
          jobs.upsert(page.items);
          const ids = page.items.map((job) => job.id);
          const release = jobs.retain(ids);
          releaseRows();
          releaseRows = release;
          patchState(
            store,
            {
              ids,
              nextAfter: page.nextAfter,
              newOnFirstPage: query.after === null ? [] : store.newOnFirstPage(),
            },
            setLoaded(),
          );
        }),
        catchError((error: unknown) => {
          patchState(store, setError(error));
          return EMPTY;
        }),
      );

    const first = (): void => {
      navigate({ ...store.query(), after: null }, []);
    };

    const filterBy = (change: Partial<JobListFilter>): void => {
      navigate({ ...store.query(), ...change, after: null }, []);
    };

    return {
      next(): void {
        const nextAfter = store.nextAfter();
        if (nextAfter !== null) {
          navigate({ ...store.query(), after: nextAfter }, [
            ...store.cursors(),
            store.query().after,
          ]);
        }
      },
      previous(): void {
        const cursors = store.cursors();
        const previousAfter = cursors.at(-1);
        if (previousAfter === undefined) {
          first();
          return;
        }
        navigate({ ...store.query(), after: previousAfter }, cursors.slice(0, -1));
      },
      first,
      toggleStatus(status: JobStatus): void {
        const current = store.query().statuses;
        filterBy({
          statuses: current.includes(status)
            ? current.filter((s) => s !== status)
            : sortStatuses([...current, status]),
        });
      },
      clearStatuses(): void {
        filterBy({ statuses: [] });
      },
      search: rxMethod<string>(
        pipe(
          debounceTime(SEARCH_DEBOUNCE_MS),
          map((q) => q.trim()),
          tap((q) => {
            if (q !== store.query().q) {
              filterBy({ q });
            }
          }),
        ),
      ),
      addTag(tag: string): void {
        const tags = addTag(store.query().tags, tag);
        if (tags !== store.query().tags) {
          filterBy({ tags });
        }
      },
      removeTag(tag: string): void {
        filterBy({ tags: removeTag(store.query().tags, tag) });
      },
      setTags(tags: readonly string[]): void {
        filterBy({ tags });
      },
      setCreated(createdFrom: string | null, createdTo: string | null): void {
        filterBy({ createdFrom, createdTo });
      },
      resetFilter(): void {
        filterBy({ ...NO_FILTER, withTasks: store.query().withTasks });
      },
      toggleTasks(): void {
        filterBy({ withTasks: !store.query().withTasks });
      },
      setLimit(limit: PageSize): void {
        navigate({ ...store.query(), limit, after: null }, []);
      },
      reload(): void {
        reloads.next();
      },
      releaseRows(): void {
        releaseRows();
        releaseRows = () => undefined;
      },
      _loadOnNavigationAndReload: rxMethod<JobListQuery>(
        switchMap((query) =>
          reloads.pipe(
            debounceTime(RELOAD_DEBOUNCE_MS),
            startWith(undefined),
            switchMap(() => load(query)),
          ),
        ),
      ),
      _reloadWhenStreamOpens: rxMethod<unknown>(
        tap(() => {
          if (loadStarted) {
            reloads.next();
          }
        }),
      ),
      _reloadFirstPageAfterLongAbsence: rxMethod<boolean>((visibility) => {
        let longAbsence = false;
        return visibility.pipe(
          skip(1),
          switchMap((visible) => {
            if (!visible) {
              return timer(RELOAD_AFTER_HIDDEN_MS).pipe(
                tap(() => {
                  longAbsence = true;
                }),
              );
            }
            if (longAbsence && loadStarted && store.isFirstPage()) {
              reloads.next();
            }
            longAbsence = false;
            return EMPTY;
          }),
        );
      }),
      _reloadOnLiveChanges: rxMethod<readonly JobUpdate[]>(
        tap((updates) => {
          const visible = new Set(store.ids());
          if (updates.some((update) => visible.has(update.jobId) && isTerminal(update.status))) {
            reloads.next();
          }
        }),
      ),
      _trackUnknownJobs: rxMethod<readonly JobUpdate[]>(
        tap((unknown) => {
          const query = store.query();
          const created = query.createdTo === null || Date.parse(query.createdTo) > Date.now();
          const matching = unknown.filter((update) => matchesFilter(query.statuses, update.status));
          if (!created || matching.length === 0) {
            return;
          }
          if (store.isFirstPage()) {
            reloads.next();
            return;
          }
          if (query.q !== '' || query.tags.length > 0) {
            return;
          }
          const fresh = matching
            .filter((update) => update.status === 'scheduled')
            .map((update) => update.jobId);
          if (fresh.length > 0) {
            patchState(store, {
              newOnFirstPage: [...new Set([...store.newOnFirstPage(), ...fresh])],
            });
          }
        }),
      ),
      _followUrl(): Observable<JobListQuery> {
        return route.queryParamMap.pipe(
          map((params) => {
            const query = parseJobListQuery(params);
            patchState(store, { query, cursors: cursorsFrom(location.getState()) });
            return query;
          }),
        );
      },
    };
  }),
  withHooks({
    onInit(store) {
      const events = inject(JobEvents);
      store._reloadWhenStreamOpens(events.opened$);
      store._reloadOnLiveChanges(events.updates$);
      store._reloadFirstPageAfterLongAbsence(inject(PageVisibility).visible$);
      store._trackUnknownJobs(events.unknownJobs$);
      store._loadOnNavigationAndReload(store._followUrl());
    },
    onDestroy(store) {
      store.releaseRows();
    },
  }),
);
