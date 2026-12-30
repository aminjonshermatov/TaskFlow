import { Component, computed, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';
import type { JobStatus } from '../model/job';

export interface JobStatusView {
  readonly label: string;
  readonly icon: string;
  readonly color: string;
}

export const JOB_STATUS_VIEWS = {
  blocked: {
    label: $localize`:@@jobStatus.blocked:Ждёт родителей`,
    icon: 'tf:lock_clock',
    color: 'var(--tf-status-blocked)',
  },
  scheduled: {
    label: $localize`:@@jobStatus.scheduled:Запланирован`,
    icon: 'tf:schedule',
    color: 'var(--tf-status-scheduled)',
  },
  queued: {
    label: $localize`:@@jobStatus.queued:В очереди`,
    icon: 'tf:hourglass_top',
    color: 'var(--tf-status-queued)',
  },
  running: {
    label: $localize`:@@jobStatus.running:Выполняется`,
    icon: 'tf:play_circle',
    color: 'var(--tf-status-running)',
  },
  retrying: {
    label: $localize`:@@jobStatus.retrying:Повтор`,
    icon: 'tf:autorenew',
    color: 'var(--tf-status-retrying)',
  },
  succeeded: {
    label: $localize`:@@jobStatus.succeeded:Успешно`,
    icon: 'tf:check_circle',
    color: 'var(--tf-status-succeeded)',
  },
  failed: {
    label: $localize`:@@jobStatus.failed:Ошибка`,
    icon: 'tf:error',
    color: 'var(--tf-status-failed)',
  },
  timed_out: {
    label: $localize`:@@jobStatus.timedOut:Таймаут`,
    icon: 'tf:timer_off',
    color: 'var(--tf-status-timed-out)',
  },
  out_of_memory: {
    label: $localize`:@@jobStatus.outOfMemory:Не хватило памяти`,
    icon: 'tf:memory',
    color: 'var(--tf-status-out-of-memory)',
  },
  lost: {
    label: $localize`:@@jobStatus.lost:Потерян`,
    icon: 'tf:link_off',
    color: 'var(--tf-status-lost)',
  },
  canceled: {
    label: $localize`:@@jobStatus.canceled:Отменён`,
    icon: 'tf:cancel',
    color: 'var(--tf-status-canceled)',
  },
  upstream_failed: {
    label: $localize`:@@jobStatus.upstreamFailed:Пропущен`,
    icon: 'tf:block',
    color: 'var(--tf-status-upstream-failed)',
  },
} as const satisfies Record<JobStatus, JobStatusView>;

@Component({
  selector: 'tf-job-status-chip',
  imports: [MatIcon],
  template: `
    <mat-icon class="tf-job-status-chip__icon" [svgIcon]="view().icon" aria-hidden="true" />
    <span>{{ view().label }}</span>
  `,
  host: {
    class: 'tf-job-status-chip',
    '[style.--tf-chip-color]': 'view().color',
    '[attr.title]': 'status()',
  },
  styles: `
    :host {
      display: inline-flex;
      align-items: center;
      gap: 0.25rem;
      padding: 0.125rem 0.5rem 0.125rem 0.25rem;
      border-radius: 999px;
      border: 1px solid color-mix(in srgb, var(--tf-chip-color) 50%, transparent);
      background: color-mix(in srgb, var(--tf-chip-color) 12%, transparent);
      color: var(--tf-chip-color);
      font: var(--mat-sys-label-medium);
      white-space: nowrap;
    }

    .tf-job-status-chip__icon {
      width: 1rem;
      height: 1rem;
      font-size: 1rem;
    }
  `,
})
export class JobStatusChip {
  readonly status = input.required<JobStatus>();

  protected readonly view = computed(() => JOB_STATUS_VIEWS[this.status()]);
}
