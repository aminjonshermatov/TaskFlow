import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { type TreeValidationResult, form, submit } from '@angular/forms/signals';
import { MatButton } from '@angular/material/button';
import { Router, RouterLink } from '@angular/router';
import { Api } from '@core/api/generated/api';
import { createTrigger } from '@core/api/generated/fn/triggers/create-trigger';
import { getTrigger } from '@core/api/generated/fn/triggers/get-trigger';
import { previewTrigger } from '@core/api/generated/fn/triggers/preview-trigger';
import { replaceTrigger } from '@core/api/generated/fn/triggers/replace-trigger';
import type { SubmitRunHttpRequest } from '@core/api/generated/models/submit-run-http-request';
import type { TriggerHttpRequest } from '@core/api/generated/models/trigger-http-request';
import { ApiError, toUserError } from '@core/http/api-error';
import { BACKGROUND_REQUEST, SHOWS_OWN_ERRORS } from '@core/http/request-options';
import {
  type JobSpecDraft,
  defaultJobSpecDraft,
  draftToSpec,
  jobSpecSchema,
  jobSpecServerErrors,
  specFromRequest,
  specToDraft,
  toSubmitRequest,
} from '@entities/job/model/job-spec';
import { JobSpecForm } from '@entities/job/ui/job-spec-form';
import {
  type Trigger,
  type TriggerKind,
  type TriggerOverlap,
  browserTimeZone,
  knownTimeZones,
} from '@entities/trigger/model/trigger';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { FORMAT_NUMBER } from '@shared/format/number';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { ErrorText, type UserError } from '@shared/ui/error-text';
import { ScheduleTemplateFields, type TemplateChoice } from './schedule-template-fields';
import {
  type Observable,
  catchError,
  debounceTime,
  filter,
  distinctUntilChanged,
  firstValueFrom,
  map,
  of,
  startWith,
  switchMap,
} from 'rxjs';

export const PREVIEW_DEBOUNCE_MS = 300;

export const SCHEDULE_FORM_MESSAGES = {
  runJson: $localize`:@@scheduleForm.runJson:Тело run-а — JSON объект, как в POST /api/runs.`,
  server: $localize`:@@scheduleForm.server:Сервер не принял расписание.`,
  chooseTemplate: $localize`:@@scheduleForm.chooseTemplate:Выберите шаблон.`,
} as const;

type Preview =
  | { readonly kind: 'idle' }
  | { readonly kind: 'ready'; readonly fires: readonly string[] }
  | { readonly kind: 'invalid'; readonly cron: string | null; readonly timeZone: string | null };

type Loaded =
  | { readonly kind: 'new' }
  | { readonly kind: 'loading' }
  | { readonly kind: 'ready'; readonly trigger: Trigger }
  | { readonly kind: 'failed'; readonly error: UserError };

const DEFAULT_RUN = JSON.stringify(
  { name: 'nightly', tasks: [{ key: 'build', command: 'make', timeoutSeconds: 600 }] },
  null,
  2,
);

interface FieldMessages {
  readonly name: readonly string[];
  readonly cron: readonly string[];
  readonly timeZone: readonly string[];
  readonly overlap: readonly string[];
  readonly run: readonly string[];
  readonly template: readonly string[];
  readonly other: readonly string[];
}

const NO_MESSAGES: FieldMessages = {
  name: [],
  cron: [],
  timeZone: [],
  overlap: [],
  run: [],
  template: [],
  other: [],
};

@Component({
  selector: 'tf-schedule-form-page',
  imports: [
    DateTimePipe,
    ErrorText,
    JobSpecForm,
    MatButton,
    RouterLink,
    ScheduleTemplateFields,
    TimeTitlePipe,
  ],
  templateUrl: './schedule-form-page.html',
  styleUrl: './schedule-form-page.scss',
})
export default class ScheduleFormPage {
  readonly id = input<string>();
  readonly template = input<string>();

  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly formatNumber = inject(FORMAT_NUMBER);

  protected readonly zones = knownTimeZones();
  protected readonly ids = {
    when: 'tf-schedule-form-when',
    cron_errors: 'tf-schedule-form-cron-errors',
    zones: 'tf-schedule-form-zones',
    run: 'tf-schedule-form-run',
    template: 'tf-schedule-form-template',
  } as const;

  protected readonly loaded = toSignal(
    toObservable(this.id).pipe(switchMap((id) => this.load(id))),
    { initialValue: { kind: 'loading' } satisfies Loaded },
  );
  private readonly trigger = computed(() => {
    const loaded = this.loaded();
    return loaded.kind === 'ready' ? loaded.trigger : null;
  });

  protected readonly name = linkedSignal(() => this.trigger()?.name ?? '');
  protected readonly cron = linkedSignal(() => this.trigger()?.cron ?? '0 9 * * 1-5');
  protected readonly timeZone = linkedSignal(() => this.trigger()?.timeZone ?? browserTimeZone());
  protected readonly overlap = linkedSignal<TriggerOverlap>(() =>
    this.trigger()?.overlap === 'allow' ? 'allow' : 'skip',
  );
  protected readonly kind = linkedSignal<TriggerKind>(() => {
    const kind = this.trigger()?.kind;
    if (kind === 'run' || kind === 'template') {
      return kind;
    }
    return this.trigger() === null && (this.template() ?? '') !== '' ? 'template' : 'job';
  });
  protected readonly storedRun = computed(() => this.trigger()?.kind === 'run');
  protected readonly templateChoice = linkedSignal<TemplateChoice>(() => {
    const stored = this.trigger()?.template;
    return stored == null
      ? { templateId: this.template() ?? '', version: null, params: {}, priority: null }
      : {
          templateId: stored.templateId,
          version: stored.version ?? null,
          params: stored.params ?? {},
          priority: stored.priority ?? null,
        };
  });
  protected readonly runJson = linkedSignal(() => {
    const run = this.trigger()?.run;
    return run === null || run === undefined ? DEFAULT_RUN : JSON.stringify(run, null, 2);
  });

  private readonly draft = linkedSignal<JobSpecDraft>(() => {
    const job = this.trigger()?.job;
    return job === null || job === undefined
      ? defaultJobSpecDraft()
      : specToDraft(specFromRequest(job));
  });
  protected readonly spec = form(this.draft, jobSpecSchema);

  protected readonly messages = signal<FieldMessages>(NO_MESSAGES);
  protected readonly scheduleMessages = computed(() => [
    ...this.messages().cron,
    ...this.messages().timeZone,
  ]);
  protected readonly failure = signal<UserError | null>(null);
  protected readonly saving = signal(false);

  protected readonly preview = toSignal(
    toObservable(
      computed(() =>
        this.loaded().kind === 'loading'
          ? null
          : { cron: this.cron().trim(), timeZone: this.timeZone().trim() },
      ),
    ).pipe(
      filter((input) => input !== null),
      debounceTime(PREVIEW_DEBOUNCE_MS),
      distinctUntilChanged((a, b) => a.cron === b.cron && a.timeZone === b.timeZone),
      switchMap(({ cron, timeZone }) =>
        cron === ''
          ? of<Preview>({ kind: 'idle' })
          : this.api.invoke(previewTrigger, { body: { cron, timeZone } }, BACKGROUND_REQUEST).pipe(
              map((result): Preview => ({ kind: 'ready', fires: result.nextFires })),
              catchError((error: unknown) =>
                of<Preview>(
                  error instanceof ApiError && error.kind === 'validation'
                    ? {
                        kind: 'invalid',
                        cron: fieldMessage(error.fieldErrors, 'cron'),
                        timeZone: fieldMessage(error.fieldErrors, 'timezone'),
                      }
                    : { kind: 'idle' },
                ),
              ),
            ),
      ),
      takeUntilDestroyed(),
    ),
    { initialValue: { kind: 'idle' } satisfies Preview },
  );

  protected readonly cronError = computed(() => {
    const preview = this.preview();
    return preview.kind === 'invalid' ? preview.cron : null;
  });
  protected readonly timeZoneError = computed(() => {
    const preview = this.preview();
    return preview.kind === 'invalid' ? preview.timeZone : null;
  });

  protected onText(event: Event, field: 'name' | 'cron' | 'timeZone' | 'runJson'): void {
    this[field].set((event.target as HTMLInputElement | HTMLTextAreaElement).value);
    this.clearMessages(field === 'runJson' ? 'run' : field);
  }

  protected setOverlap(overlap: TriggerOverlap): void {
    this.overlap.set(overlap);
    this.clearMessages('overlap');
  }

  private clearMessages(field: keyof FieldMessages): void {
    if (this.messages()[field].length > 0) {
      this.messages.update((messages) => ({ ...messages, [field]: [] }));
    }
  }

  protected async save(): Promise<void> {
    if (this.saving()) {
      return;
    }
    this.messages.set(NO_MESSAGES);
    this.failure.set(null);
    if (this.kind() === 'job') {
      await submit(this.spec, async () => this.send());
      return;
    }
    await this.send();
  }

  private async send(): Promise<TreeValidationResult> {
    const body = this.body();
    if (body === null) {
      return undefined;
    }
    this.saving.set(true);
    try {
      const id = this.id();
      const saved = await firstValueFrom(
        id === undefined
          ? this.api.invoke(createTrigger, { body }, SHOWS_OWN_ERRORS)
          : this.api.invoke(replaceTrigger, { triggerId: id, body }, SHOWS_OWN_ERRORS),
      );
      await this.router.navigate(['/schedules', saved.id]);
      return undefined;
    } catch (error: unknown) {
      return this.failed(error);
    } finally {
      this.saving.set(false);
    }
  }

  private body(): TriggerHttpRequest | null {
    const name = this.name().trim();
    const base = {
      cron: this.cron().trim(),
      timeZone: this.timeZone().trim(),
      overlap: this.overlap(),
      ...(name === '' ? {} : { name }),
    };
    if (this.kind() === 'job') {
      return { ...base, job: { ...toSubmitRequest(draftToSpec(this.draft())), startAt: null } };
    }
    if (this.kind() === 'template') {
      const choice = this.templateChoice();
      if (choice.templateId === '') {
        this.messages.set({ ...NO_MESSAGES, template: [SCHEDULE_FORM_MESSAGES.chooseTemplate] });
        return null;
      }
      const params = Object.fromEntries(
        Object.entries(choice.params).filter(([, value]) => value !== ''),
      );
      return {
        ...base,
        template: {
          templateId: choice.templateId,
          version: choice.version,
          params,
          ...(choice.priority === null ? {} : { priority: choice.priority }),
        },
      };
    }
    try {
      const run = JSON.parse(this.runJson()) as unknown;
      if (typeof run !== 'object' || run === null || Array.isArray(run)) {
        throw new SyntaxError('not an object');
      }
      return { ...base, run: run as SubmitRunHttpRequest };
    } catch {
      this.messages.set({ ...NO_MESSAGES, run: [SCHEDULE_FORM_MESSAGES.runJson] });
      return null;
    }
  }

  private failed(error: unknown): TreeValidationResult {
    if (!(error instanceof ApiError) || error.kind !== 'validation') {
      this.failure.set(toUserError(error));
      return undefined;
    }
    const jobErrors: Record<string, readonly string[]> = {};
    const messages = {
      name: [],
      cron: [],
      timeZone: [],
      overlap: [],
      run: [],
      template: [],
      other: [],
    } as {
      -readonly [K in keyof FieldMessages]: string[];
    };
    for (const [key, values] of Object.entries(error.fieldErrors)) {
      const field = key.toLowerCase();
      if (field.startsWith('job.')) {
        jobErrors[key.slice(4)] = values;
      } else if (field.startsWith('template')) {
        messages.template.push(
          ...values.map((value) => `${key.slice('Template.'.length)}: ${value}`),
        );
      } else if (field.startsWith('run')) {
        messages.run.push(...values.map((value) => `${key}: ${value}`));
      } else if (field === 'name' || field === 'cron' || field === 'overlap') {
        messages[field].push(...values);
      } else if (field === 'timezone') {
        messages.timeZone.push(...values);
      } else {
        messages.other.push(...values);
      }
    }
    const { fieldErrors, otherDetails } = jobSpecServerErrors(
      this.spec,
      jobErrors,
      this.formatNumber,
    );
    messages.other.push(...otherDetails);
    this.messages.set(messages);
    this.failure.set({ message: SCHEDULE_FORM_MESSAGES.server, detail: null });
    return fieldErrors;
  }

  private load(id: string | undefined): Observable<Loaded> {
    if (id === undefined || id === '') {
      return of<Loaded>({ kind: 'new' });
    }
    return this.api.invoke(getTrigger, { triggerId: id }, SHOWS_OWN_ERRORS).pipe(
      map((trigger): Loaded => ({ kind: 'ready', trigger })),
      startWith<Loaded>({ kind: 'loading' }),
      catchError((error: unknown) => of<Loaded>({ kind: 'failed', error: toUserError(error) })),
    );
  }
}

function fieldMessage(
  errors: Readonly<Record<string, readonly string[]>>,
  field: string,
): string | null {
  const entry = Object.entries(errors).find(([key]) => key.toLowerCase() === field);
  return entry?.[1].join(' ') ?? null;
}
