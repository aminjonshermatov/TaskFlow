import { Component, computed, inject, signal } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatCheckbox } from '@angular/material/checkbox';
import {
  MAT_DIALOG_DATA,
  type MatDialog,
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogTitle,
} from '@angular/material/dialog';
import type { RetryJobHttpRequest } from '@core/api/generated/models/retry-job-http-request';
import type { Observable } from 'rxjs';

export type RetryDownstream = NonNullable<RetryJobHttpRequest['downstream']>;

export interface RetryDialogData {
  readonly nextAttempt: number;
  readonly inRun: boolean;
}

export type RetryDialogResult = RetryDownstream | 'job' | undefined;

@Component({
  selector: 'tf-retry-dialog',
  imports: [
    MatButton,
    MatCheckbox,
    MatDialogActions,
    MatDialogClose,
    MatDialogContent,
    MatDialogTitle,
  ],
  host: { class: 'tf-retry-dialog' },
  template: `
    <h2 mat-dialog-title i18n="@@retryDialog.title">Повторить job?</h2>
    <mat-dialog-content>
      <p i18n="@@retryDialog.message">
        Команда запустится ещё раз попыткой {{ data.nextAttempt }}. Автоматических повторов после
        неё не будет.
      </p>
      @if (data.inRun) {
        <p i18n="@@retryDialog.skipped">
          Задачи ниже, пропущенные из-за этой ошибки, снова будут ждать её результата.
        </p>
        <mat-checkbox
          class="tf-retry-dialog__all"
          [checked]="all()"
          (change)="all.set($event.checked)"
          i18n="@@retryDialog.all"
          >Перезапустить и завершённые задачи ниже</mat-checkbox
        >
      }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button matButton type="button" [mat-dialog-close]="undefined" i18n="@@retryDialog.cancel">
        Не надо
      </button>
      <button
        matButton="filled"
        class="tf-retry-dialog__confirm"
        type="button"
        [mat-dialog-close]="result()"
        i18n="@@retryDialog.confirm"
      >
        Повторить
      </button>
    </mat-dialog-actions>
  `,
})
export class RetryDialog {
  protected readonly data = inject<RetryDialogData>(MAT_DIALOG_DATA);
  protected readonly all = signal(false);

  protected readonly result = computed((): RetryDialogResult => {
    if (!this.data.inRun) {
      return 'job';
    }
    return this.all() ? 'all' : 'skipped';
  });
}

export function askToRetry(
  dialog: MatDialog,
  data: RetryDialogData,
): Observable<RetryDialogResult> {
  return dialog
    .open<RetryDialog, RetryDialogData, RetryDialogResult>(RetryDialog, {
      data,
      autoFocus: 'dialog',
      restoreFocus: true,
    })
    .afterClosed();
}
