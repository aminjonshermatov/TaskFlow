import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButton } from '@angular/material/button';
import {
  MatCell,
  MatCellDef,
  MatColumnDef,
  MatHeaderCell,
  MatHeaderCellDef,
  MatHeaderRow,
  MatHeaderRowDef,
  MatRow,
  MatRowDef,
  MatTable,
} from '@angular/material/table';
import { RouterLink } from '@angular/router';
import { Clock } from '@core/time/clock';
import { coresOf } from '@entities/job/model/job-spec';
import { NumberPipe } from '@shared/format/number.pipe';
import { RelativeTimePipe } from '@shared/format/relative-time.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { type JobWorker, WorkersStore } from './workers.store';

const BASE_COLUMNS = ['id', 'job', 'limits', 'lastSeenAt'] as const;
const WITH_HOST = ['id', 'host', 'job', 'limits', 'lastSeenAt'] as const;

@Component({
  selector: 'tf-workers-page',
  imports: [
    MatButton,
    MatCell,
    MatCellDef,
    MatColumnDef,
    MatHeaderCell,
    MatHeaderCellDef,
    MatHeaderRow,
    MatHeaderRowDef,
    MatRow,
    MatRowDef,
    MatTable,
    NumberPipe,
    RelativeTimePipe,
    RouterLink,
    TimeTitlePipe,
  ],
  templateUrl: './workers-page.html',
  styleUrl: './workers-page.scss',
})
export default class WorkersPage {
  protected readonly store = inject(WorkersStore);
  protected readonly now = toSignal(inject(Clock).now$, { initialValue: Date.now() });

  protected readonly columns = computed(() => (this.store.showHost() ? WITH_HOST : BASE_COLUMNS));

  protected readonly coresOf = coresOf;

  protected readonly trackById = (_: number, worker: JobWorker): string => worker.id;
}
