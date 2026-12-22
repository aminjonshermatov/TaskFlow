import { Component, inject } from '@angular/core';
import { MatButton } from '@angular/material/button';
import {
  MAT_SNACK_BAR_DATA,
  MatSnackBarAction,
  MatSnackBarActions,
  MatSnackBarLabel,
  MatSnackBarRef,
} from '@angular/material/snack-bar';
import { ErrorText, type UserError } from '@shared/ui/error-text';

@Component({
  selector: 'tf-error-snack',
  imports: [ErrorText, MatButton, MatSnackBarAction, MatSnackBarActions, MatSnackBarLabel],
  template: `
    <div matSnackBarLabel><tf-error-text [error]="error" /></div>
    <div matSnackBarActions>
      <button
        matButton
        matSnackBarAction
        type="button"
        (click)="ref.dismissWithAction()"
        i18n="@@notifications.dismiss"
      >
        Закрыть
      </button>
    </div>
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
    }
  `,
})
export class ErrorSnack {
  protected readonly error = inject<UserError>(MAT_SNACK_BAR_DATA);
  protected readonly ref = inject<MatSnackBarRef<ErrorSnack>>(MatSnackBarRef);
}
