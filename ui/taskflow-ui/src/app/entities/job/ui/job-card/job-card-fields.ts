import { CdkCopyToClipboard } from '@angular/cdk/clipboard';
import { Component, DestroyRef, inject, input, signal } from '@angular/core';
import { MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { Elapsed } from '@core/time/elapsed';
import type { Job } from '../../model/job';
import { LIMIT_DEFAULT_TEXT, coresOf } from '../../model/job-spec';
import { PRIORITY_TEXT } from '../../model/job-priority';
import { JobPriorityBadge } from '../job-priority-badge';
import { JobRetryPolicy } from '../job-retry-policy';
import { NumberPipe } from '@shared/format/number.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { COPIED_FEEDBACK_MS } from '@shared/ui/copied-feedback';

export { COPIED_FEEDBACK_MS } from '@shared/ui/copied-feedback';

export type JobCardFieldsView = Omit<
  Job,
  | 'status'
  | 'currentAttempt'
  | 'attemptLimit'
  | 'reopens'
  | 'attempts'
  | 'name'
  | 'description'
  | 'tags'
  | 'runId'
  | 'taskKey'
  | 'triggerId'
> & {
  readonly firstStartedAt: string | null;
  readonly appliedMemoryMiB: number | null;
  readonly appliedCpuMillis: number | null;
};

export function sameFields(a: JobCardFieldsView | null, b: JobCardFieldsView | null): boolean {
  if (a === null || b === null) {
    return a === b;
  }
  return (
    a.id === b.id &&
    a.command === b.command &&
    a.createdAt === b.createdAt &&
    a.startAt === b.startAt &&
    a.dueAt === b.dueAt &&
    a.finishedAt === b.finishedAt &&
    a.timeoutSeconds === b.timeoutSeconds &&
    a.memoryMiB === b.memoryMiB &&
    a.cpuMillis === b.cpuMillis &&
    a.holdMinutes === b.holdMinutes &&
    a.priority === b.priority &&
    a.appliedMemoryMiB === b.appliedMemoryMiB &&
    a.appliedCpuMillis === b.appliedCpuMillis &&
    a.firstStartedAt === b.firstStartedAt &&
    a.retry.maxAttempts === b.retry.maxAttempts &&
    a.retry.backoffSeconds === b.retry.backoffSeconds &&
    a.retry.retryOn.join() === b.retry.retryOn.join()
  );
}

@Component({
  selector: 'tf-job-card-fields',
  imports: [
    CdkCopyToClipboard,
    DateTimePipe,
    Elapsed,
    JobPriorityBadge,
    JobRetryPolicy,
    MatIcon,
    MatIconButton,
    NumberPipe,
    TimeTitlePipe,
  ],
  host: { class: 'tf-job-card-fields' },
  template: `
    <div class="tf-job-card-fields__command">
      <pre class="tf-mono" tabindex="0" i18n-aria-label="@@jobCard.command" aria-label="Команда">{{
        fields().command
      }}</pre>
      <button
        matIconButton
        type="button"
        i18n-aria-label="@@jobCard.copyCommand"
        aria-label="Скопировать команду"
        [cdkCopyToClipboard]="fields().command"
        (cdkCopyToClipboardCopied)="onCopied($event)"
      >
        <mat-icon [svgIcon]="copied() ? 'tf:check' : 'tf:content_copy'" />
      </button>
    </div>

    <dl class="tf-job-card-fields__list">
      <div>
        <dt i18n="@@jobCard.createdAt">Создан</dt>
        <dd [title]="fields().createdAt | timeTitle">{{ fields().createdAt | dateTime }}</dd>
      </div>
      <div>
        <dt i18n="@@jobCard.startAt">Старт</dt>
        <dd [title]="fields().startAt | timeTitle">{{ fields().startAt | dateTime }}</dd>
      </div>
      <div>
        <dt i18n="@@jobCard.dueAt">Следующий запуск</dt>
        <dd [title]="fields().dueAt | timeTitle">{{ (fields().dueAt | dateTime) || '—' }}</dd>
      </div>
      <div>
        <dt i18n="@@jobCard.finishedAt">Завершён</dt>
        <dd [title]="fields().finishedAt | timeTitle">
          {{ (fields().finishedAt | dateTime) || '—' }}
        </dd>
      </div>
      <div>
        <dt i18n="@@jobCard.duration">Длительность</dt>
        <dd><tf-elapsed [from]="fields().firstStartedAt" [to]="fields().finishedAt" /></dd>
      </div>
      <div>
        <dt i18n="@@jobCard.timeout">Таймаут</dt>
        <dd i18n="@@jobCard.timeoutValue">{{ fields().timeoutSeconds | tfNumber }} с</dd>
      </div>
      <div class="tf-job-card-fields__priority">
        <dt i18n="@@jobCard.priority">Приоритет</dt>
        <dd>
          @if (fields().priority === 'normal') {
            {{ priorityText.normal }}
          } @else {
            <tf-job-priority-badge [priority]="fields().priority" [labeled]="true" />
          }
        </dd>
      </div>
      <div>
        <dt i18n="@@limits.memory">Память</dt>
        @if (fields().memoryMiB; as memoryMiB) {
          <dd i18n="@@limits.memoryValue">{{ memoryMiB | tfNumber }} MiB</dd>
        } @else if (fields().appliedMemoryMiB; as memoryMiB) {
          <dd class="tf-job-card-fields__applied" i18n="@@limits.memoryApplied">
            {{ memoryMiB | tfNumber }} MiB (по умолчанию)
          </dd>
        } @else {
          <dd>{{ limitDefault }}</dd>
        }
      </div>
      <div>
        <dt i18n="@@limits.cpu">CPU, ядра</dt>
        @if (fields().cpuMillis; as cpuMillis) {
          <dd>{{ coresOf(cpuMillis) | tfNumber }}</dd>
        } @else if (fields().appliedCpuMillis; as cpuMillis) {
          <dd class="tf-job-card-fields__applied" i18n="@@limits.cpuApplied">
            {{ coresOf(cpuMillis) | tfNumber }} (по умолчанию)
          </dd>
        } @else {
          <dd>{{ limitDefault }}</dd>
        }
      </div>
      @if (fields().holdMinutes; as minutes) {
        <div class="tf-job-card-fields__hold">
          <dt i18n="@@hold.label">Песочница при ошибке</dt>
          <dd i18n="@@hold.value">хранить {{ minutes | tfNumber }} мин</dd>
        </div>
      }
      <div class="tf-job-card-fields__wide">
        <dt i18n="@@jobCard.retries">Ретраи</dt>
        <dd><tf-job-retry-policy [retry]="fields().retry" /></dd>
      </div>
    </dl>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: 1rem;
    }

    .tf-job-card-fields__command {
      display: flex;
      align-items: flex-start;
      gap: 0.5rem;
      padding: 0.5rem 0.25rem 0.5rem 0.75rem;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--mat-sys-corner-small);
      background: var(--mat-sys-surface-container-lowest);
    }

    pre {
      flex: 1;
      max-height: 40vh;
      margin: 0.5rem 0;
      overflow: auto;
      overscroll-behavior: contain;
      white-space: pre-wrap;
      word-break: break-word;
    }

    pre:focus-visible {
      outline: 2px solid var(--mat-sys-primary);
      outline-offset: 2px;
    }

    .tf-job-card-fields__list {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(12rem, 1fr));
      gap: 0.75rem 1.5rem;
      margin: 0;
    }

    .tf-job-card-fields__wide {
      grid-column: 1 / -1;
    }

    dt {
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-label-medium);
    }

    dd {
      margin: 0.125rem 0 0;
      font: var(--mat-sys-body-medium);
      font-variant-numeric: tabular-nums;
    }
  `,
})
export class JobCardFields {
  readonly fields = input.required<JobCardFieldsView>();

  protected readonly coresOf = coresOf;
  protected readonly priorityText = PRIORITY_TEXT;
  protected readonly limitDefault = LIMIT_DEFAULT_TEXT;
  protected readonly copied = signal(false);
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      clearTimeout(this.timer);
    });
  }

  protected onCopied(success: boolean): void {
    if (!success) {
      return;
    }
    this.copied.set(true);
    clearTimeout(this.timer);
    this.timer = setTimeout(() => {
      this.copied.set(false);
    }, COPIED_FEEDBACK_MS);
  }
}
