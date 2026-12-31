import { Component, computed, inject, input, model, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { Api } from '@core/api/generated/api';
import { getTemplateVersion } from '@core/api/generated/fn/templates/get-template-version';
import { listTemplateVersions } from '@core/api/generated/fn/templates/list-template-versions';
import { listTemplates } from '@core/api/generated/fn/templates/list-templates';
import { getTemplate } from '@core/api/generated/fn/templates/get-template';
import type { JobPriority } from '@entities/job/model/job-priority';
import { JobPrioritySelect } from '@entities/job/ui/job-priority-select';
import {
  PARAM_ENV_PREFIX,
  PARAM_VALUE_MAX,
  templatePriorityText,
} from '@entities/template/model/template';
import { debounceTime, distinctUntilChanged, map, of, switchMap } from 'rxjs';

export interface TemplateChoice {
  readonly templateId: string;
  readonly version: number | null;
  readonly params: Readonly<Record<string, string>>;
  readonly priority: JobPriority | null;
}

export const TEMPLATE_SEARCH_LIMIT = 50;
export const SEARCH_DEBOUNCE_MS = 250;

@Component({
  selector: 'tf-schedule-template-fields',
  imports: [JobPrioritySelect],
  template: `
    <label class="tf-schedule-template__field">
      <span i18n="@@scheduleTemplate.template">Шаблон</span>
      <input
        type="search"
        class="tf-schedule-template__search"
        i18n-placeholder="@@scheduleTemplate.searchPlaceholder"
        placeholder="Поиск по имени"
        [value]="query()"
        (input)="query.set(text($event))"
      />
      <select class="tf-schedule-template__template" (change)="setTemplate(text($event))">
        <option value="" [selected]="value().templateId === ''" i18n="@@scheduleTemplate.choose">
          — выберите —
        </option>
        @for (template of options(); track template.id) {
          <option [value]="template.id" [selected]="template.id === value().templateId">
            {{ template.name }}
          </option>
        }
      </select>
    </label>
    @if (value().templateId !== '') {
      <label class="tf-schedule-template__field">
        <span i18n="@@scheduleTemplate.version">Версия</span>
        <select class="tf-schedule-template__version" (change)="setVersion(text($event))">
          <option value="" [selected]="value().version === null" i18n="@@scheduleTemplate.latest">
            последняя на момент срабатывания
          </option>
          @for (version of versions(); track version.version) {
            <option
              [value]="version.version"
              [selected]="version.version === value().version"
              i18n="@@scheduleTemplate.versionOption"
            >
              v{{ version.version }}
            </option>
          }
        </select>
      </label>
      <label class="tf-schedule-template__field">
        <span i18n="@@scheduleTemplate.priority">Приоритет</span>
        <tf-job-priority-select
          class="tf-schedule-template__priority"
          [value]="value().priority"
          [unset]="templatePriority()"
          (valueChange)="setPriority($event)"
        />
      </label>
      @for (param of params(); track param.name) {
        <label class="tf-schedule-template__field">
          <span>
            <code class="tf-mono">{{ envPrefix }}{{ param.name }}</code>
            @if (param.required) {
              <span class="tf-schedule-template__required" i18n="@@scheduleTemplate.required"
                >обязательный</span
              >
            }
          </span>
          <input
            type="text"
            spellcheck="false"
            [attr.data-param]="param.name"
            [attr.maxlength]="valueMax"
            [placeholder]="param.default ?? ''"
            [value]="value().params[param.name] ?? ''"
            (input)="setParam(param.name, text($event))"
          />
        </label>
      }
    }
    @for (message of errors(); track $index) {
      <p class="tf-schedule-template__error" role="alert">{{ message }}</p>
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: 0.75rem;
      max-width: 48rem;
    }

    .tf-schedule-template__field {
      display: flex;
      flex-direction: column;
      gap: 0.25rem;

      input,
      select {
        box-sizing: border-box;
        padding: 0.5rem 0.75rem;
        border: 1px solid var(--mat-sys-outline);
        border-radius: var(--mat-sys-corner-extra-small);
        background: var(--mat-sys-surface-container-lowest);
        color: var(--mat-sys-on-surface);
        font: var(--mat-sys-body-large);
      }
    }

    .tf-schedule-template__required {
      margin-left: 0.5rem;
      color: var(--mat-sys-primary);
      font: var(--mat-sys-label-small);
    }

    .tf-schedule-template__error {
      margin: 0;
      color: var(--mat-sys-error);
      font: var(--mat-sys-body-small);
    }
  `,
})
export class ScheduleTemplateFields {
  readonly value = model.required<TemplateChoice>();
  readonly errors = input<readonly string[]>([]);

  private readonly api = inject(Api);
  protected readonly envPrefix = PARAM_ENV_PREFIX;
  protected readonly valueMax = PARAM_VALUE_MAX;

  protected readonly query = signal('');
  private readonly found = toSignal(
    toObservable(this.query).pipe(
      debounceTime(SEARCH_DEBOUNCE_MS),
      map((q) => q.trim()),
      distinctUntilChanged(),
      switchMap((q) =>
        this.api
          .invoke(listTemplates, { q: q === '' ? undefined : q, limit: TEMPLATE_SEARCH_LIMIT })
          .pipe(map((page) => page.items)),
      ),
    ),
    { initialValue: [] },
  );
  private readonly chosen = toSignal(
    toObservable(computed(() => this.value().templateId)).pipe(
      distinctUntilChanged(),
      switchMap((templateId) =>
        templateId === ''
          ? of(null)
          : this.api
              .invoke(getTemplate, { templateId })
              .pipe(map((template) => ({ id: template.id, name: template.name }))),
      ),
    ),
    { initialValue: null },
  );
  protected readonly options = computed(() => {
    const found = this.found();
    const chosen = this.chosen();
    return chosen === null || found.some((template) => template.id === chosen.id)
      ? found
      : [chosen, ...found];
  });
  protected readonly versions = toSignal(
    toObservable(computed(() => this.value().templateId)).pipe(
      switchMap((templateId) =>
        templateId === '' ? of([]) : this.api.invoke(listTemplateVersions, { templateId }),
      ),
    ),
    { initialValue: [] },
  );
  private readonly version = toSignal(
    toObservable(
      computed(() => ({ templateId: this.value().templateId, version: this.value().version }), {
        equal: (a, b) => a.templateId === b.templateId && a.version === b.version,
      }),
    ).pipe(
      switchMap(({ templateId, version }) =>
        templateId === ''
          ? of(null)
          : version === null
            ? this.api.invoke(getTemplate, { templateId }).pipe(map((template) => template.version))
            : this.api.invoke(getTemplateVersion, { templateId, version }),
      ),
    ),
    { initialValue: null },
  );
  protected readonly params = computed(() => this.version()?.params ?? []);
  protected readonly templatePriority = computed(() =>
    templatePriorityText(this.version()?.definition.priority),
  );

  protected text(event: Event): string {
    return (event.target as HTMLInputElement | HTMLSelectElement).value;
  }

  protected setTemplate(templateId: string): void {
    this.value.set({ templateId, version: null, params: {}, priority: null });
  }

  protected setVersion(raw: string): void {
    this.value.update((value) => ({ ...value, version: raw === '' ? null : Number(raw) }));
  }

  protected setPriority(priority: JobPriority | null): void {
    this.value.update((value) => ({ ...value, priority }));
  }

  protected setParam(name: string, text: string): void {
    this.value.update((value) => ({ ...value, params: { ...value.params, [name]: text } }));
  }
}
