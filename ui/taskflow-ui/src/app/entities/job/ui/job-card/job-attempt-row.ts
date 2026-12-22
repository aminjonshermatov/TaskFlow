import { Component, computed, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';
import { MatTooltip } from '@angular/material/tooltip';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { Elapsed } from '@core/time/elapsed';
import type { JobStatus } from '../../model/job';
import type { JobAttempt } from '../../model/job-attempt';
import { JOB_STATUS_VIEWS, JobStatusChip } from '../job-status-chip';

@Component({
  selector: 'tf-job-attempt-row',
  imports: [DateTimePipe, Elapsed, JobStatusChip, MatIcon, MatTooltip],
  host: { role: 'row', class: 'tf-job-attempt-row' },
  template: `
    <div role="cell" class="tf-job-attempt-row__number">{{ attempt().attempt }}</div>
    <div role="cell" class="tf-mono tf-job-attempt-row__worker" [title]="attempt().workerId ?? ''">
      {{ attempt().workerId ?? '—' }}
    </div>
    <div role="cell" class="tf-job-attempt-row__result">
      @if (attempt().result; as result) {
        <tf-job-status-chip [status]="result" />
        @if (mismatchWith(); as jobStatus) {
          <mat-icon
            class="tf-job-attempt-row__mismatch"
            svgIcon="tf:info"
            tabindex="0"
            role="img"
            [attr.aria-label]="mismatchText()"
            [matTooltip]="mismatchText()"
          />
        }
      } @else {
        <span class="tf-job-attempt-row__none" i18n="@@jobAttempt.inProgress">идёт</span>
      }
    </div>
    <div role="cell" class="tf-job-attempt-row__number">{{ attempt().exitCode ?? '—' }}</div>
    <div role="cell" class="tf-job-attempt-row__error" [title]="attempt().error ?? ''">
      {{ attempt().error ?? '—' }}
    </div>
    <div role="cell" class="tf-job-attempt-row__number">
      {{ (attempt().startedAt | dateTime) || '—' }}
    </div>
    <div role="cell" class="tf-job-attempt-row__number">
      {{ (attempt().finishedAt | dateTime) || '—' }}
    </div>
    <div role="cell" class="tf-job-attempt-row__number">
      <tf-elapsed [from]="attempt().startedAt" [to]="endedAt()" />
    </div>
  `,
  styles: `
    :host {
      display: grid;
      grid-template-columns: var(--tf-attempt-columns);
      align-items: center;
      gap: 0.75rem;
      min-height: 2.75rem;
      padding: 0 0.5rem;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
      font: var(--mat-sys-body-medium);
    }

    .tf-job-attempt-row__number {
      font-variant-numeric: tabular-nums;
    }

    .tf-job-attempt-row__worker,
    .tf-job-attempt-row__error {
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
    }

    .tf-job-attempt-row__result {
      display: flex;
      align-items: center;
      gap: 0.25rem;
    }

    .tf-job-attempt-row__mismatch {
      width: 1.25rem;
      height: 1.25rem;
      color: var(--mat-sys-tertiary);
      cursor: help;
    }

    .tf-job-attempt-row__none {
      color: var(--mat-sys-on-surface-variant);
    }
  `,
})
export class JobAttemptRow {
  readonly attempt = input.required<JobAttempt>();
  readonly mismatchWith = input<JobStatus | null>(null);
  readonly jobFinishedAt = input<string | null>(null);

  protected readonly endedAt = computed(() => {
    const attempt = this.attempt();
    if (attempt.finishedAt !== null) {
      return attempt.finishedAt;
    }
    return attempt.result === null ? null : this.jobFinishedAt();
  });

  protected readonly mismatchText = computed(() => {
    const jobStatus = this.mismatchWith();
    const result = this.attempt().result;
    if (jobStatus === null || result === null) {
      return '';
    }
    const job = JOB_STATUS_VIEWS[jobStatus].label;
    const attempt = JOB_STATUS_VIEWS[result].label;
    return $localize`:@@jobAttempt.mismatch:Статус job-а — «${job}:job:», а попытка закончилась как «${attempt}:attempt:». Отмена пришла, когда команда уже завершалась: статус job-а — решение пользователя, результат попытки — что случилось с процессом.`;
  });
}
