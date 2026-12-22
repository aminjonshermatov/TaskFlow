import { Location } from '@angular/common';
import { computed, inject } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { Api } from '@core/api/generated/api';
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
  merge,
  pipe,
  switchMap,
  tap,
} from 'rxjs';
import {
  DEFAULT_PAGE_SIZE,
  type JobListQuery,
  type PageSize,
  cursorsFrom,
  parseJobListQuery,
  toQueryParams,
} from './job-list-query';

export const RELOAD_DEBOUNCE_MS = 300;

interface JobListState {
  readonly query: JobListQuery;
  readonly cursors: readonly (string | null)[];
  readonly ids: readonly string[];
  readonly nextAfter: string | null;
  readonly newOnFirstPage: readonly string[];
}

const initialState: JobListState = {
  query: { status: null, limit: DEFAULT_PAGE_SIZE, after: null },
  cursors: [],
  ids: [],
  nextAfter: null,
  newOnFirstPage: [],
};

function matchesFilter(status: JobStatus | null, update: JobUpdate): boolean {
  return status === null || update.status === status;
}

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
      newCount: computed(() => newOnFirstPage().length),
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
        return api.invoke(listJobs, {
          status: query.status ?? undefined,
          limit: query.limit,
          after: query.after ?? undefined,
        });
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
      setStatus(status: JobStatus | null): void {
        navigate({ ...store.query(), status, after: null }, []);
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
        pipe(
          (navigations) =>
            merge(
              navigations,
              reloads.pipe(
                debounceTime(RELOAD_DEBOUNCE_MS),
                map(() => store.query()),
              ),
            ),
          switchMap(load),
        ),
      ),
      _reloadWhenStreamOpens: rxMethod<unknown>(
        tap(() => {
          if (loadStarted) {
            reloads.next();
          }
        }),
      ),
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
          const status = store.query().status;
          const matching = unknown.filter((update) => matchesFilter(status, update));
          if (matching.length === 0) {
            return;
          }
          if (store.isFirstPage()) {
            reloads.next();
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
      store._trackUnknownJobs(events.unknownJobs$);
      store._loadOnNavigationAndReload(store._followUrl());
    },
    onDestroy(store) {
      store.releaseRows();
    },
  }),
);
