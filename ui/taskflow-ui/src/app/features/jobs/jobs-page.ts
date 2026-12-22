import { Component, inject } from '@angular/core';
import { MatButton } from '@angular/material/button';
import type { JobStatus } from '@entities/job/model/job';
import { JOB_STATUS_VIEWS } from '@entities/job/ui/job-status-chip';
import { JobListStore } from './job-list.store';
import { PAGE_SIZES } from './job-list-query';
import { JobRow } from './job-row';
import { NumberPipe } from '@shared/format/number.pipe';

const STATUSES = Object.keys(JOB_STATUS_VIEWS) as JobStatus[];

@Component({
  selector: 'tf-jobs-page',
  imports: [JobRow, MatButton, NumberPipe],
  providers: [JobListStore],
  templateUrl: './jobs-page.html',
  styleUrl: './jobs-page.scss',
})
export default class JobsPage {
  protected readonly store = inject(JobListStore);
  protected readonly statuses = STATUSES;
  protected readonly views = JOB_STATUS_VIEWS;
  protected readonly pageSizes = PAGE_SIZES;

  protected changeLimit(event: Event): void {
    const value = Number((event.target as HTMLSelectElement).value);
    const size = PAGE_SIZES.find((candidate) => candidate === value);
    if (size !== undefined) {
      this.store.setLimit(size);
    }
  }
}
