import { Component, computed, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';
import { MatTooltip } from '@angular/material/tooltip';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { Elapsed } from '@core/time/elapsed';
import type { JobStatus } from '../../model/job';
import type { JobAttempt } from '../../model/job-attempt';
import { JOB_STATUS_VIEWS, JobStatusChip } from '../job-status-chip';

@Component({
  selector: 'tf-job-attempt-row',
  imports: [DateTimePipe, Elapsed, JobStatusChip, MatIcon, MatTooltip, TimeTitlePipe],
  host: { role: 'row', class: 'tf-job-attempt-row' },
  template: `
    <div role="cell" class="tf-job-attempt-row__number">{{ attempt().attempt }}</div>
    <div
      role="cell"
      class="tf-mono tf-job-attempt-row__worker tf-job-attempt-row__detail"
      i18n-data-label="@@jobCard.attempt.worker"
      data-label="Воркер"
      [title]="attempt().workerId ?? ''"
    >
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
      @if (attempt().terminalOpenedAt; as openedAt) {
        <mat-icon
          class="tf-job-attempt-row__terminal"
          svgIcon="tf:terminal"
          tabindex="0"
          role="img"
          [attr.aria-label]="terminalText"
          [matTooltip]="terminalText + ' ' + (openedAt | timeTitle)"
        />
      }
    </div>
    <div
      role="cell"
      class="tf-job-attempt-row__number tf-job-attempt-row__detail"
      i18n-data-label="@@jobCard.attempt.exitCode"
      data-label="Exit code"
    >
      {{ attempt().exitCode ?? '—' }}
    </div>
    <div
      role="cell"
      class="tf-job-attempt-row__error tf-job-attempt-row__detail"
      i18n-data-label="@@jobCard.attempt.error"
      data-label="Ошибка"
      [title]="attempt().error ?? ''"
    >
      {{ attempt().error ?? '—' }}
    </div>
    <div
      role="cell"
      class="tf-job-attempt-row__number tf-job-attempt-row__detail"
      i18n-data-label="@@jobCard.attempt.startedAt"
      data-label="Начало"
      [title]="attempt().startedAt | timeTitle"
    >
      {{ (attempt().startedAt | dateTime) || '—' }}
    </div>
    <div
      role="cell"
      class="tf-job-attempt-row__number tf-job-attempt-row__detail"
      i18n-data-label="@@jobCard.attempt.finishedAt"
      data-label="Конец"
      [title]="attempt().finishedAt | timeTitle"
    >
      {{ (attempt().finishedAt | dateTime) || '—' }}
    </div>
    <div role="cell" class="tf-job-attempt-row__number tf-job-attempt-row__elapsed">
      <tf-elapsed [from]="elapsedFrom()" [to]="attempt().finishedAt" />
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

    .tf-job-attempt-row__mismatch,
    .tf-job-attempt-row__terminal {
      flex: none;
      width: 1.25rem;
      height: 1.25rem;
      font-size: 1.25rem;
      color: var(--mat-sys-tertiary);
      cursor: help;
    }

    @container (max-width: 56rem) {
      :host {
        grid-template-columns: 2rem minmax(0, 1fr) auto;
        row-gap: 0.125rem;
        padding: 0.5rem;
      }

      .tf-job-attempt-row__result {
        order: 1;
      }

      .tf-job-attempt-row__elapsed {
        order: 2;
      }

      .tf-job-attempt-row__detail {
        order: 3;
        grid-column: 2 / -1;
        color: var(--mat-sys-on-surface-variant);
        font: var(--mat-sys-body-small);
      }

      .tf-job-attempt-row__detail::before {
        content: attr(data-label) ': ';
      }
    }

    .tf-job-attempt-row__none {
      color: var(--mat-sys-on-surface-variant);
    }
  `,
})
export class JobAttemptRow {
  readonly attempt = input.required<JobAttempt>();
  readonly mismatchWith = input<JobStatus | null>(null);

  protected readonly terminalText = $localize`:@@jobAttempt.terminalOpened:Открывали терминал: результат мог измениться не только из-за команды.`;

  protected readonly elapsedFrom = computed(() => {
    const attempt = this.attempt();
    return attempt.result !== null && attempt.finishedAt === null ? null : attempt.startedAt;
  });

  protected readonly mismatchText = computed(() => {
    const jobStatus = this.mismatchWith();
    const result = this.attempt().result;
    if (jobStatus === null || result === null) {
      return '';
    }
    const job = JOB_STATUS_VIEWS[jobStatus].label;
    const attempt = JOB_STATUS_VIEWS[result].label;
    return $localize`:@@jobAttempt.mismatch:Статус job-а — «${job}:job:», а попытка закончилась как «${attempt}:attempt:». Так бывает, когда job отменили во время паузы перед ретраем или пока команда завершалась: статус job-а — решение пользователя, результат попытки — что случилось с процессом.`;
  });
}
