import { Component, computed, input } from '@angular/core';
import type { JobStatus } from '@entities/job/model/job';
import { JOB_STATUS_VIEWS } from '@entities/job/ui/job-status-chip';

export const STATUS_ORDER: readonly JobStatus[] = [
  'succeeded',
  'running',
  'queued',
  'retrying',
  'scheduled',
  'blocked',
  'failed',
  'timed_out',
  'out_of_memory',
  'lost',
  'upstream_failed',
  'canceled',
];

interface Segment {
  readonly status: JobStatus;
  readonly count: number;
  readonly percent: number;
}

export function segmentsOf(counts: Readonly<Record<string, number>>): readonly Segment[] {
  const total = Object.values(counts).reduce((sum, count) => sum + count, 0);
  if (total === 0) {
    return [];
  }
  return STATUS_ORDER.flatMap((status) => {
    const count = counts[status] ?? 0;
    return count === 0 ? [] : [{ status, count, percent: (count * 100) / total }];
  });
}

@Component({
  selector: 'tf-run-task-bar',
  host: {
    class: 'tf-run-task-bar',
    role: 'img',
    '[attr.aria-label]': 'summary()',
    '[attr.title]': 'summary()',
  },
  template: `
    @for (segment of segments(); track segment.status) {
      <span
        [attr.class]="'tf-run-task-bar__segment tf-run-task-bar__segment--' + segment.status"
        [attr.style]="'flex-basis: ' + segment.percent + '%'"
      ></span>
    }
  `,
  styles: `
    :host {
      display: flex;
      width: 100%;
      min-width: 6rem;
      height: 0.5rem;
      border-radius: 999px;
      overflow: hidden;
      background: var(--mat-sys-surface-container-high);
    }

    .tf-run-task-bar__segment {
      flex-grow: 0;
      flex-shrink: 0;
    }
    .tf-run-task-bar__segment--blocked {
      background: var(--tf-status-blocked);
    }
    .tf-run-task-bar__segment--scheduled {
      background: var(--tf-status-scheduled);
    }
    .tf-run-task-bar__segment--queued {
      background: var(--tf-status-queued);
    }
    .tf-run-task-bar__segment--running {
      background: var(--tf-status-running);
    }
    .tf-run-task-bar__segment--retrying {
      background: var(--tf-status-retrying);
    }
    .tf-run-task-bar__segment--succeeded {
      background: var(--tf-status-succeeded);
    }
    .tf-run-task-bar__segment--failed {
      background: var(--tf-status-failed);
    }
    .tf-run-task-bar__segment--timed_out {
      background: var(--tf-status-timed-out);
    }
    .tf-run-task-bar__segment--out_of_memory {
      background: var(--tf-status-out-of-memory);
    }
    .tf-run-task-bar__segment--lost {
      background: var(--tf-status-lost);
    }
    .tf-run-task-bar__segment--upstream_failed {
      background: var(--tf-status-upstream-failed);
    }
    .tf-run-task-bar__segment--canceled {
      background: var(--tf-status-canceled);
    }
  `,
})
export class RunTaskBar {
  readonly counts = input.required<Readonly<Record<string, number>>>();

  protected readonly segments = computed(() => segmentsOf(this.counts()));
  protected readonly summary = computed(() =>
    this.segments()
      .map((segment) => `${JOB_STATUS_VIEWS[segment.status].label}: ${String(segment.count)}`)
      .join(' · '),
  );
}
