import { Component, computed, inject, input } from '@angular/core';
import type { FieldTree, ValidationError } from '@angular/forms/signals';
import { FORMAT_NUMBER, type FormatNumber } from '@shared/format/number';
import { ErrorText, type UserError } from '@shared/ui/error-text';

export function errorMessage(error: ValidationError, format: FormatNumber): string {
  if (error.message !== undefined) {
    return error.message;
  }
  switch (error.kind) {
    case 'required':
      return $localize`:@@fieldError.required:Обязательное поле.`;
    case 'min':
      return $localize`:@@fieldError.min:Не меньше ${format((error as ValidationError & { min: number }).min)}:min:.`;
    case 'max':
      return $localize`:@@fieldError.max:Не больше ${format((error as ValidationError & { max: number }).max)}:max:.`;
    case 'parse':
      return $localize`:@@fieldError.parse:Некорректное значение.`;
    default:
      return $localize`:@@fieldError.invalid:Проверьте значение.`;
  }
}

export function errorDetail(error: ValidationError): string | null {
  return 'detail' in error && typeof error.detail === 'string' ? error.detail : null;
}

@Component({
  selector: 'tf-field-errors',
  imports: [ErrorText],
  host: { class: 'tf-field-errors', '[id]': 'id()' },
  template: `
    @for (error of errors(); track $index) {
      <tf-error-text [error]="error" />
    }
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      color: var(--mat-sys-error);
      font: var(--mat-sys-body-small);
    }

    :host:empty {
      display: none;
    }
  `,
})
export class FieldErrors {
  readonly field = input.required<FieldTree<unknown>>();
  readonly id = input<string | null>(null);
  private readonly format = inject(FORMAT_NUMBER);

  protected readonly errors = computed((): readonly UserError[] => {
    const state = this.field()();
    return state.touched()
      ? state.errors().map((error) => ({
          message: errorMessage(error, this.format),
          detail: errorDetail(error),
        }))
      : [];
  });
}
