import { Component, input } from '@angular/core';

export interface UserError {
  readonly message: string;
  readonly detail: string | null;
}

@Component({
  selector: 'tf-error-text',
  host: { class: 'tf-error-text' },
  template: `
    <span class="tf-error-text__message">{{ error().message }}</span>
    @if (error().detail; as detail) {
      <span class="tf-error-text__detail" lang="en">{{ detail }}</span>
    }
  `,
  styles: `
    :host {
      display: inline-flex;
      flex-direction: column;
      gap: 0.125rem;
    }

    .tf-error-text__detail {
      font: var(--mat-sys-body-small);
      opacity: 0.8;
    }
  `,
})
export class ErrorText {
  readonly error = input.required<UserError>();
}
