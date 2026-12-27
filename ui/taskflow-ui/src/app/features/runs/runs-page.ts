import { Component, inject } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { shortJobId } from '@entities/job/model/job';
import { JobStatusChip } from '@entities/job/ui/job-status-chip';
import { RunTaskBar } from '@entities/run/ui/run-task-bar';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { NumberPipe } from '@shared/format/number.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { ErrorText } from '@shared/ui/error-text';
import { RunsStore } from './runs.store';

@Component({
  selector: 'tf-runs-page',
  imports: [
    DateTimePipe,
    ErrorText,
    JobStatusChip,
    MatButton,
    MatIcon,
    NumberPipe,
    RouterLink,
    RunTaskBar,
    TimeTitlePipe,
  ],
  template: `
    <h1 class="tf-page-title" i18n="@@runs.title">Runs</h1>
    @if (store.error(); as error) {
      <tf-error-text [error]="error" />
    } @else if (store.loaded() && store.items().length === 0) {
      <p class="tf-runs__empty" i18n="@@runs.empty">
        Run-ов пока нет. Run создаётся через POST /api/runs.
      </p>
    } @else {
      <div
        class="tf-runs__table"
        role="table"
        i18n-aria-label="@@runs.tableLabel"
        aria-label="Run-ы"
      >
        <div class="tf-runs__row tf-runs__row--head" role="row">
          <span role="columnheader" i18n="@@runs.column.status">Статус</span>
          <span role="columnheader" i18n="@@runs.column.name">Run</span>
          <span role="columnheader" i18n="@@runs.column.tasks">Задачи</span>
          <span role="columnheader" i18n="@@runs.column.created">Создан</span>
          <span role="columnheader" i18n="@@runs.column.finished">Завершён</span>
        </div>
        @for (run of store.items(); track run.id) {
          <div class="tf-runs__row" role="row">
            <span role="cell"><tf-job-status-chip [status]="run.status" /></span>
            <span role="cell" class="tf-runs__name">
              <a [routerLink]="['/runs', run.id]" [title]="run.name ?? run.id">{{
                run.name ?? shortId(run.id)
              }}</a>
            </span>
            <span role="cell" class="tf-runs__tasks">
              <tf-run-task-bar [counts]="run.taskStatusCounts" />
              <span class="tf-runs__count">{{ run.taskCount | tfNumber }}</span>
            </span>
            <span role="cell" [title]="run.createdAt | timeTitle">{{
              run.createdAt | dateTime
            }}</span>
            <span role="cell" [title]="run.finishedAt | timeTitle">{{
              run.finishedAt | dateTime
            }}</span>
          </div>
        }
      </div>
      <div class="tf-runs__pager">
        <button
          matButton
          type="button"
          [disabled]="!store.hasPrevious()"
          (click)="store.first()"
          i18n="@@runs.first"
        >
          В начало
        </button>
        <button
          matButton
          type="button"
          [disabled]="!store.hasPrevious()"
          (click)="store.previous()"
        >
          <mat-icon svgIcon="tf:arrow_back" />
          <span i18n="@@runs.previous">Назад</span>
        </button>
        <button
          matButton
          type="button"
          [disabled]="!store.hasNext()"
          (click)="store.next()"
          i18n="@@runs.next"
        >
          Вперёд
        </button>
      </div>
    }
  `,
  styles: `
    .tf-runs__empty {
      color: var(--mat-sys-on-surface-variant);
    }

    .tf-runs__table {
      display: grid;
      grid-template-columns:
        max-content minmax(10rem, 2fr) minmax(10rem, 2fr)
        max-content max-content;
      column-gap: 1rem;
    }

    .tf-runs__row {
      display: contents;
    }

    .tf-runs__row > span {
      display: flex;
      align-items: center;
      gap: 0.5rem;
      min-width: 0;
      padding: 0.5rem 0;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
    }

    .tf-runs__row--head > span {
      font: var(--mat-sys-label-large);
      color: var(--mat-sys-on-surface-variant);
    }

    .tf-runs__name a {
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
    }

    .tf-runs__count {
      font-variant-numeric: tabular-nums;
      color: var(--mat-sys-on-surface-variant);
    }

    .tf-runs__pager {
      display: flex;
      gap: 0.5rem;
      margin-top: 1rem;
    }
  `,
})
export default class RunsPage {
  protected readonly store = inject(RunsStore);
  protected readonly shortId = shortJobId;
}
