import { CdkCopyToClipboard } from '@angular/cdk/clipboard';
import { Component, DestroyRef, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { JobsStore } from '@entities/job/data/jobs.store';
import { type JobStatus, shortJobId } from '@entities/job/model/job';
import { JobPriorityBadge } from '@entities/job/ui/job-priority-badge';
import { JobStatusChip } from '@entities/job/ui/job-status-chip';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { COPIED_FEEDBACK_MS } from '@shared/ui/copied-feedback';
import { JobListStore } from './job-list.store';
import { matchesFilter } from './job-list-query';
import { NumberPipe } from '@shared/format/number.pipe';

@Component({
  selector: 'tf-job-row',
  imports: [
    CdkCopyToClipboard,
    DateTimePipe,
    JobPriorityBadge,
    JobStatusChip,
    NumberPipe,
    RouterLink,
    TimeTitlePipe,
  ],
  host: {
    role: 'row',
    class: 'tf-job-row',
    '[class.tf-job-row--muted]': 'muted()',
  },
  template: `
    @if (job(); as job) {
      <div role="cell"><tf-job-status-chip [status]="job.status" /></div>
      <div role="cell">
        <button
          type="button"
          class="tf-job-row__id tf-mono"
          [class.tf-job-row__id--copied]="copied()"
          [cdkCopyToClipboard]="job.id"
          (cdkCopyToClipboardCopied)="onCopied($event)"
          [title]="job.id"
          i18n-aria-label="@@jobs.copyId"
          aria-label="Скопировать id {{ job.id }}"
        >
          @if (copied()) {
            <span i18n="@@jobs.idCopied">Скопировано</span>
          } @else {
            {{ shortId() }}
          }
        </button>
      </div>
      <div role="cell" class="tf-job-row__job">
        @if (job.name) {
          <a class="tf-job-row__name" [routerLink]="['/jobs', job.id]" [title]="job.name">{{
            job.name
          }}</a>
        }
        @if (job.priority !== 'normal') {
          <tf-job-priority-badge [priority]="job.priority" />
        }
        @if (job.runId; as runId) {
          <a
            class="tf-job-row__run"
            [routerLink]="['/runs', runId]"
            [queryParams]="{ task: job.id }"
            i18n-title="@@jobs.openRun"
            title="Открыть run этой задачи"
            i18n="@@jobs.runTask"
            >run · {{ job.taskKey }}</a
          >
        }
        @if (job.tags.length > 0) {
          <span class="tf-job-row__tags">
            @for (tag of job.tags; track tag) {
              <button
                type="button"
                class="tf-job-row__tag"
                [class.tf-job-row__tag--active]="filterTags().includes(tag)"
                (click)="list.addTag(tag)"
                i18n-title="@@jobs.filterByTag"
                title="Фильтровать по тегу"
              >
                {{ tag }}
              </button>
            }
          </span>
        }
      </div>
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

    .tf-job-row__id {
      padding: 0;
      border: 0;
      background: none;
      color: var(--mat-sys-on-surface-variant);
      font-size: var(--mat-sys-body-small-size);
      cursor: pointer;
    }

    .tf-job-row__id:hover {
      color: var(--mat-sys-primary);
      text-decoration: underline;
    }

    .tf-job-row__id--copied {
      color: var(--mat-sys-primary);
      font-family: inherit;
    }

    .tf-job-row__job {
      display: flex;
      flex-direction: column;
      gap: 0.125rem;
      min-width: 0;
    }

    .tf-job-row__name {
      overflow: hidden;
      color: inherit;
      font: var(--mat-sys-title-small);
      white-space: nowrap;
      text-overflow: ellipsis;
    }

    .tf-job-row__run {
      color: var(--mat-sys-tertiary);
      font: var(--mat-sys-label-medium);
      white-space: nowrap;
    }

    .tf-job-row__tags {
      display: flex;
      flex-wrap: wrap;
      gap: 0.25rem;
    }

    .tf-job-row__tag {
      padding: 0 0.5rem;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: 999px;
      background: none;
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-label-medium);
      cursor: pointer;
    }

    .tf-job-row__tag--active {
      border-color: var(--mat-sys-primary);
      color: var(--mat-sys-primary);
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

  protected readonly list = inject(JobListStore);

  readonly jobId = input.required<string>();
  readonly statuses = input<readonly JobStatus[]>([]);

  protected readonly job = computed(() => this.jobs.entityMap()[this.jobId()]);
  protected readonly shortId = computed(() => shortJobId(this.jobId()));
  protected readonly copied = signal(false);
  private timer: ReturnType<typeof setTimeout> | undefined;
  protected readonly filterTags = computed(() => this.list.query().tags);
  protected readonly muted = computed(() => {
    const job = this.job();
    return job !== undefined && !matchesFilter(this.statuses(), job.status);
  });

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
