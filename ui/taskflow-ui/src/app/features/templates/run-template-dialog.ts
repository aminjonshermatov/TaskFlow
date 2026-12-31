import { Component, inject, signal } from '@angular/core';
import { MatButton } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  type MatDialog,
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { Api } from '@core/api/generated/api';
import { runTemplate } from '@core/api/generated/fn/templates/run-template';
import { ApiError, toUserError } from '@core/http/api-error';
import { IdempotencyKeys } from '@core/http/idempotency-keys';
import { SHOWS_OWN_ERRORS } from '@core/http/request-options';
import type { JobPriority } from '@entities/job/model/job-priority';
import { JobPrioritySelect } from '@entities/job/ui/job-priority-select';
import {
  PARAM_ENV_PREFIX,
  PARAM_VALUE_MAX,
  type TemplateVersion,
  overriddenIn,
  templatePriorityText,
} from '@entities/template/model/template';
import { ErrorText, type UserError } from '@shared/ui/error-text';
import { type Observable, firstValueFrom } from 'rxjs';

export interface RunTemplateData {
  readonly templateId: string;
  readonly templateName: string;
  readonly version: TemplateVersion;
}

export const RUN_TEMPLATE_MESSAGES = {
  required: $localize`:@@runTemplate.required:Обязательный параметр.`,
} as const;

@Component({
  selector: 'tf-run-template-dialog',
  imports: [
    ErrorText,
    JobPrioritySelect,
    MatButton,
    MatDialogActions,
    MatDialogClose,
    MatDialogContent,
    MatDialogTitle,
  ],
  template: `
    <h2 mat-dialog-title i18n="@@runTemplate.title">
      Запустить «{{ data.templateName }}» v{{ data.version.version }}
    </h2>
    <form
      mat-dialog-content
      class="tf-run-template"
      novalidate
      (submit)="$event.preventDefault(); run()"
    >
      <label class="tf-run-template__field">
        <span i18n="@@runTemplate.name">Имя run-а (необязательно)</span>
        <input
          type="text"
          maxlength="200"
          [placeholder]="data.templateName"
          [value]="name()"
          (input)="name.set(text($event))"
        />
      </label>
      <label class="tf-run-template__field tf-run-template__priority">
        <span i18n="@@runTemplate.priority">Приоритет</span>
        <tf-job-priority-select [(value)]="priority" [unset]="templatePriority" />
        @if (ownPriorityTasks.length > 0) {
          <span class="tf-run-template__hint" i18n="@@runTemplate.ownPriority"
            >Задачи со своим приоритетом ({{ ownPriorityTasks.join(', ') }}) его сохранят.</span
          >
        }
      </label>
      @for (param of data.version.params; track param.name) {
        <label
          class="tf-run-template__field"
          [class.tf-run-template__field--invalid]="errorOf(param.name) !== null"
        >
          <span>
            <code class="tf-mono">{{ param.name }}</code>
            @if (param.required) {
              <span class="tf-run-template__required" i18n="@@runTemplate.requiredMark"
                >обязательный</span
              >
            }
          </span>
          @if (param.description; as description) {
            <span class="tf-run-template__hint">{{ description }}</span>
          }
          <input
            type="text"
            spellcheck="false"
            [attr.data-param]="param.name"
            [attr.maxlength]="valueMax"
            [attr.aria-invalid]="errorOf(param.name) !== null"
            [placeholder]="param.default ?? ''"
            [value]="values()[param.name] ?? ''"
            (input)="setValue(param.name, text($event))"
          />
          <span class="tf-run-template__hint">\${{ envPrefix }}{{ param.name }}</span>
          @if (overridden(param.name); as tasks) {
            @if (tasks.length > 0) {
              <span
                class="tf-run-template__hint tf-run-template__overridden"
                i18n="@@runTemplate.overridden"
                >В задачах {{ tasks.join(', ') }} задано своё значение — там это поле не
                действует.</span
              >
            }
          }
          @if (errorOf(param.name); as error) {
            <span class="tf-run-template__error" role="alert">{{ error }}</span>
          }
        </label>
      } @empty {
        <p class="tf-run-template__hint" i18n="@@runTemplate.noParams">
          У этой версии нет параметров.
        </p>
      }
      @if (failure(); as error) {
        <p class="tf-run-template__failure" role="alert"><tf-error-text [error]="error" /></p>
      }
    </form>
    <mat-dialog-actions align="end">
      <button matButton type="button" mat-dialog-close i18n="@@runTemplate.cancel">Отмена</button>
      <button
        matButton="filled"
        type="button"
        class="tf-run-template__submit"
        [disabled]="running()"
        (click)="run()"
        i18n="@@runTemplate.submit"
      >
        Запустить
      </button>
    </mat-dialog-actions>
  `,
  styles: `
    .tf-run-template {
      display: flex;
      flex-direction: column;
      gap: 1rem;
      min-width: min(28rem, 80vw);
    }

    .tf-run-template__field {
      display: flex;
      flex-direction: column;
      gap: 0.25rem;

      input {
        padding: 0.5rem 0.75rem;
        border: 1px solid var(--mat-sys-outline);
        border-radius: var(--mat-sys-corner-extra-small);
        background: var(--mat-sys-surface-container-lowest);
        color: var(--mat-sys-on-surface);
        font: var(--mat-sys-body-large);
      }
    }

    .tf-run-template__field--invalid input {
      border-color: var(--mat-sys-error);
    }

    .tf-run-template__required {
      margin-left: 0.5rem;
      color: var(--mat-sys-primary);
      font: var(--mat-sys-label-small);
    }

    .tf-run-template__hint {
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-small);
    }

    .tf-run-template__error,
    .tf-run-template__failure {
      margin: 0;
      color: var(--mat-sys-error);
      font: var(--mat-sys-body-small);
    }
  `,
})
export class RunTemplateDialog {
  protected readonly data = inject<RunTemplateData>(MAT_DIALOG_DATA);
  private readonly ref = inject<MatDialogRef<RunTemplateDialog, string>>(MatDialogRef);
  private readonly api = inject(Api);
  private readonly keys = new IdempotencyKeys();

  protected readonly envPrefix = PARAM_ENV_PREFIX;
  protected readonly valueMax = PARAM_VALUE_MAX;
  protected readonly name = signal('');
  protected readonly priority = signal<JobPriority | null>(null);
  protected readonly templatePriority = templatePriorityText(this.data.version.definition.priority);
  protected readonly ownPriorityTasks = this.data.version.definition.tasks
    .filter((task) => task.priority != null)
    .map((task) => task.key);
  protected readonly values = signal<Record<string, string>>({});
  protected readonly errors = signal<Record<string, string>>({});
  protected readonly failure = signal<UserError | null>(null);
  protected readonly running = signal(false);

  protected text(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  protected setValue(name: string, value: string): void {
    this.values.update((values) => ({ ...values, [name]: value }));
    if (Object.hasOwn(this.errors(), name)) {
      this.errors.update((errors) =>
        Object.fromEntries(Object.entries(errors).filter(([key]) => key !== name)),
      );
    }
  }

  protected overridden(name: string): readonly string[] {
    return overriddenIn(this.data.version.definition.tasks, name);
  }

  protected errorOf(name: string): string | null {
    return this.errors()[name] ?? null;
  }

  protected async run(): Promise<void> {
    if (this.running()) {
      return;
    }
    const params = Object.fromEntries(
      Object.entries(this.values()).filter(([, value]) => value !== ''),
    );
    const missing = this.data.version.params
      .filter((param) => param.required === true && (params[param.name] ?? '') === '')
      .map((param) => param.name);
    if (missing.length > 0) {
      this.errors.set(
        Object.fromEntries(missing.map((name) => [name, RUN_TEMPLATE_MESSAGES.required])),
      );
      return;
    }
    const name = this.name().trim();
    const priority = this.priority();
    const body = {
      version: this.data.version.version,
      params,
      ...(name === '' ? {} : { name }),
      ...(priority === null ? {} : { priority }),
    };
    this.running.set(true);
    this.failure.set(null);
    try {
      const run = await firstValueFrom(
        this.api.invoke(
          runTemplate,
          { templateId: this.data.templateId, 'Idempotency-Key': this.keys.keyFor(body), body },
          SHOWS_OWN_ERRORS,
        ),
      );
      this.ref.close(run.id);
    } catch (error: unknown) {
      if (error instanceof ApiError && error.kind === 'validation') {
        this.errors.set(
          Object.fromEntries(
            Object.entries(error.fieldErrors).flatMap(([key, messages]) =>
              key.startsWith('Params.') ? [[key.slice('Params.'.length), messages.join(' ')]] : [],
            ),
          ),
        );
      }
      this.failure.set(toUserError(error));
    } finally {
      this.running.set(false);
    }
  }
}

export function openRunTemplate(
  dialog: MatDialog,
  data: RunTemplateData,
): Observable<string | undefined> {
  return dialog
    .open<RunTemplateDialog, RunTemplateData, string>(RunTemplateDialog, {
      data,
      autoFocus: 'first-tabbable',
    })
    .afterClosed();
}
