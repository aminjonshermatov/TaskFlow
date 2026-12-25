import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { JobsStore } from '@entities/job/data/jobs.store';
import type { JobStatus } from '@entities/job/model/job';
import { JobStatusChip } from '@entities/job/ui/job-status-chip';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { matchesFilter } from './job-list-query';
import { NumberPipe } from '@shared/format/number.pipe';

@Component({
  selector: 'tf-job-row',
  imports: [DateTimePipe, JobStatusChip, NumberPipe, RouterLink, TimeTitlePipe],
  host: {
    role: 'row',
    class: 'tf-job-row',
    '[class.tf-job-row--muted]': 'muted()',
  },
  template: `
    @if (job(); as job) {
      <div role="cell"><tf-job-status-chip [status]="job.status" /></div>
      <div role="cell" class="tf-job-row__command">
        <a class="tf-mono" [routerLink]="['/jobs', job.id]" [title]="job.command">{{
          job.command
        }}</a>
      </div>
      <div role="cell" class="tf-job-row__number">
        {{ job.currentAttempt | tfNumber }} / {{ job.retry.maxAttempts | tfNumber }}
      </div>
      <div role="cell" class="tf-job-row__number" [title]="job.createdAt | timeTitle">
        {{ job.createdAt | dateTime }}
      </div>
      <div role="cell" class="tf-job-row__number" [title]="job.startAt | timeTitle">
        {{ job.startAt | dateTime }}
      </div>
      <div role="cell" class="tf-job-row__number" [title]="job.finishedAt | timeTitle">
        @if (job.finishedAt) {
          {{ job.finishedAt | dateTime }}
        } @else {
          <span class="tf-job-row__none" i18n="@@jobs.notFinished">—</span>
        }
      </div>
    }
  `,
  styles: `
    :host {
      display: grid;
      grid-template-columns: var(--tf-job-columns);
      align-items: center;
      gap: 0.75rem;
      min-height: 3rem;
      padding: 0 0.5rem;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
      font: var(--mat-sys-body-medium);
    }

    :host(.tf-job-row--muted) {
      opacity: 0.5;
    }

    .tf-job-row__command {
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
    }

    .tf-job-row__command a {
      color: inherit;
    }

    .tf-job-row__number {
      font-variant-numeric: tabular-nums;
    }

    .tf-job-row__none {
      color: var(--mat-sys-on-surface-variant);
    }
  `,
})
export class JobRow {
  private readonly jobs = inject(JobsStore);

  readonly jobId = input.required<string>();
  readonly statusFilter = input<JobStatus | null>(null);

  protected readonly job = computed(() => this.jobs.entityMap()[this.jobId()]);
  protected readonly muted = computed(() => {
    const job = this.job();
    return job !== undefined && !matchesFilter(this.statusFilter(), job.status);
  });
}
