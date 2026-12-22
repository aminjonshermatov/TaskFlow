import { Component, computed, input } from '@angular/core';
import type { FieldTree, ValidationError } from '@angular/forms/signals';

export function errorMessage(error: ValidationError): string {
  if (error.message !== undefined) {
    return error.message;
  }
  switch (error.kind) {
    case 'required':
      return $localize`:@@fieldError.required:Обязательное поле.`;
    case 'min':
      return $localize`:@@fieldError.min:Не меньше ${(error as ValidationError & { min: number }).min}:min:.`;
    case 'max':
      return $localize`:@@fieldError.max:Не больше ${(error as ValidationError & { max: number }).max}:max:.`;
    case 'parse':
      return $localize`:@@fieldError.parse:Некорректное значение.`;
    default:
      return $localize`:@@fieldError.invalid:Проверьте значение.`;
  }
}

@Component({
  selector: 'tf-field-errors',
  host: { class: 'tf-field-errors', '[id]': 'id()' },
  template: `
    @for (message of messages(); track $index) {
      <span>{{ message }}</span>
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

  protected readonly messages = computed(() => {
    const state = this.field()();
    return state.touched() ? state.errors().map(errorMessage) : [];
  });
}
