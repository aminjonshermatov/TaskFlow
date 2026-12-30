import { computed, inject } from '@angular/core';
import { Api } from '@core/api/generated/api';
import { listRuns } from '@core/api/generated/fn/runs/list-runs';
import { archiveTemplate } from '@core/api/generated/fn/templates/archive-template';
import { getTemplate } from '@core/api/generated/fn/templates/get-template';
import { getTemplateVersion } from '@core/api/generated/fn/templates/get-template-version';
import { restoreTemplate } from '@core/api/generated/fn/templates/restore-template';
import { listTemplateVersions } from '@core/api/generated/fn/templates/list-template-versions';
import { ApiError, toUserError } from '@core/http/api-error';
import { SHOWS_OWN_ERRORS } from '@core/http/request-options';
import type { RunSummary } from '@entities/run/model/run';
import type { RunLayout } from '@entities/run/model/run-layout';
import { RunLayoutEngine } from '@entities/run/data/run-layout-engine';
import { layoutRequest } from '@entities/run/model/run-layout';
import {
  type Template,
  type TemplateVersion,
  type TemplateVersionSummary,
  templateEdges,
  versionLayout,
} from '@entities/template/model/template';
import type { UserError } from '@shared/ui/error-text';
import { patchState, signalStore, withComputed, withMethods, withState } from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import {
  EMPTY,
  type Observable,
  catchError,
  forkJoin,
  defer,
  map,
  of,
  pipe,
  switchMap,
  tap,
} from 'rxjs';

export const TEMPLATE_RUNS_SHOWN = 10;
const NOT_FOUND = 404;

interface TemplateState {
  readonly id: string | null;
  readonly template: Template | null;
  readonly versions: readonly TemplateVersionSummary[];
  readonly version: TemplateVersion | null;
  readonly layout: RunLayout | null;
  readonly runs: readonly RunSummary[];
  readonly notFound: boolean;
  readonly error: UserError | null;
  readonly actionError: UserError | null;
  readonly deleting: boolean;
}

const initial: TemplateState = {
  id: null,
  template: null,
  versions: [],
  version: null,
  layout: null,
  runs: [],
  notFound: false,
  error: null,
  actionError: null,
  deleting: false,
};

export const TemplateStore = signalStore(
  withState(initial),
  withComputed(({ version }) => ({
    names: computed(
      (): ReadonlyMap<string, string> =>
        new Map(
          (version()?.definition.tasks ?? []).map((task) => [task.key, task.name ?? task.key]),
        ),
    ),
    rules: computed(
      () =>
        new Map(
          (version()?.definition.tasks ?? []).map((task) => [
            task.key,
            task.triggerRule ?? 'all_success',
          ]),
        ),
    ),
  })),
  withMethods((store) => {
    const api = inject(Api);
    const layouts = inject(RunLayoutEngine);

    const layoutOf = (version: TemplateVersion): Observable<RunLayout | null> => {
      const stored = versionLayout(version);
      if (stored !== null) {
        return of(stored);
      }
      const tasks = version.definition.tasks.map((task) => ({ key: task.key, jobId: task.key }));
      return defer(() =>
        layouts.layout(layoutRequest({ tasks, edges: templateEdges(version.definition.tasks) })),
      ).pipe(catchError(() => of(null)));
    };

    const showVersion = (version: TemplateVersion): Observable<unknown> =>
      layoutOf(version).pipe(
        tap((layout) => {
          patchState(store, { version, layout });
        }),
      );

    return {
      show: rxMethod<{ readonly id: string; readonly version: number | null }>(
        pipe(
          switchMap(({ id, version }) => {
            const loaded = store.id() === id ? store.template() : null;
            if (store.id() !== id) {
              patchState(store, { ...initial, id });
            }
            const template$: Observable<Template> =
              loaded === null
                ? forkJoin([
                    api.invoke(getTemplate, { templateId: id }, SHOWS_OWN_ERRORS),
                    api.invoke(listTemplateVersions, { templateId: id }, SHOWS_OWN_ERRORS),
                    api.invoke(
                      listRuns,
                      { templateId: id, limit: TEMPLATE_RUNS_SHOWN },
                      SHOWS_OWN_ERRORS,
                    ),
                  ]).pipe(
                    map(([template, versions, runs]) => {
                      patchState(store, { template, versions, runs: runs.items, error: null });
                      return template;
                    }),
                  )
                : of(loaded);
            return template$.pipe(
              switchMap((template) =>
                version === null || version === template.latestVersion
                  ? showVersion(template.version)
                  : api
                      .invoke(getTemplateVersion, { templateId: id, version }, SHOWS_OWN_ERRORS)
                      .pipe(switchMap(showVersion)),
              ),
              catchError((error: unknown) => {
                patchState(
                  store,
                  error instanceof ApiError && error.status === NOT_FOUND
                    ? { notFound: true }
                    : { error: toUserError(error) },
                );
                return EMPTY;
              }),
            );
          }),
        ),
      ),
      archive(): void {
        const id = store.id();
        const template = store.template();
        if (id === null || template === null || store.deleting()) {
          return;
        }
        patchState(store, { deleting: true, actionError: null });
        api.invoke(archiveTemplate, { templateId: id }, SHOWS_OWN_ERRORS).subscribe({
          next: () => {
            patchState(store, {
              deleting: false,
              template: { ...template, archivedAt: new Date().toISOString() },
            });
          },
          error: (error: unknown) => {
            patchState(store, { deleting: false, actionError: toUserError(error) });
          },
        });
      },
      restore(): void {
        const id = store.id();
        if (id === null || store.deleting()) {
          return;
        }
        patchState(store, { deleting: true, actionError: null });
        api.invoke(restoreTemplate, { templateId: id }, SHOWS_OWN_ERRORS).subscribe({
          next: (template) => {
            patchState(store, { deleting: false, template });
          },
          error: (error: unknown) => {
            patchState(store, { deleting: false, actionError: toUserError(error) });
          },
        });
      },
    };
  }),
);
