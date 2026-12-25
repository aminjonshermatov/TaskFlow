import { Component, computed, inject } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { toUserError } from '@core/http/api-error';
import type { JobStatus } from '@entities/job/model/job';
import { parseLocalDateTime, toLocalDateTimeInput } from '@entities/job/model/job-spec';
import { JOB_STATUS_VIEWS } from '@entities/job/ui/job-status-chip';
import { JobTagInput } from '@entities/job/ui/job-tag-input';
import { JobListStore } from './job-list.store';
import { PAGE_SIZES, hasFilter } from './job-list-query';
import { JobRow } from './job-row';
import { NumberPipe } from '@shared/format/number.pipe';
import { ErrorText } from '@shared/ui/error-text';

const STATUSES = Object.keys(JOB_STATUS_VIEWS) as JobStatus[];

function localInput(iso: string | null): string {
  return iso === null ? '' : toLocalDateTimeInput(new Date(iso));
}

@Component({
  selector: 'tf-jobs-page',
  imports: [ErrorText, JobRow, JobTagInput, MatButton, NumberPipe],
  providers: [JobListStore],
  templateUrl: './jobs-page.html',
  styleUrl: './jobs-page.scss',
})
export default class JobsPage {
  protected readonly store = inject(JobListStore);
  protected readonly statuses = STATUSES;
  protected readonly views = JOB_STATUS_VIEWS;
  protected readonly pageSizes = PAGE_SIZES;
  protected readonly loadError = computed(() => {
    const error = this.store.error();
    return error === null ? null : toUserError(error);
  });
  protected readonly filtered = computed(() => hasFilter(this.store.query()));
  protected readonly createdFrom = computed(() => localInput(this.store.query().createdFrom));
  protected readonly createdTo = computed(() => localInput(this.store.query().createdTo));

  protected changeLimit(event: Event): void {
    const value = Number((event.target as HTMLSelectElement).value);
    const size = PAGE_SIZES.find((candidate) => candidate === value);
    if (size !== undefined) {
      this.store.setLimit(size);
    }
  }

  protected onSearch(event: Event): void {
    this.store.search((event.target as HTMLInputElement).value);
  }

  protected onCreated(event: Event, edge: 'from' | 'to'): void {
    const input = event.target as HTMLInputElement;
    const parsed = input.value === '' ? null : parseLocalDateTime(input.value);
    const iso = parsed === null ? null : parsed.toISOString();
    const { createdFrom, createdTo } = this.store.query();
    const [from, to] = edge === 'from' ? [iso, createdTo] : [createdFrom, iso];
    if (from !== null && to !== null && from >= to) {
      input.value = localInput(edge === 'from' ? createdFrom : createdTo);
      return;
    }
    this.store.setCreated(from, to);
  }
}
