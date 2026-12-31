import { Component, input, model, output } from '@angular/core';
import type { FormValueControl } from '@angular/forms/signals';
import { JOB_PRIORITIES, type JobPriority, PRIORITY_TEXT } from '../model/job-priority';

@Component({
  selector: 'tf-job-priority-select',
  template: `
    <select
      class="tf-job-priority-select"
      [disabled]="disabled()"
      [attr.aria-invalid]="invalid()"
      [attr.aria-describedby]="describedBy()"
      (change)="choose($event)"
      (blur)="touch.emit()"
    >
      @if (unset(); as text) {
        <option value="" [selected]="value() === null">{{ text }}</option>
      }
      @for (level of levels; track level) {
        <option [value]="level" [selected]="level === value()">{{ texts[level] }}</option>
      }
    </select>
  `,
  styles: `
    :host {
      display: block;
    }

    .tf-job-priority-select {
      box-sizing: border-box;
      width: 100%;
      max-width: 16rem;
      padding: 0.5rem 0.75rem;
      border: 1px solid var(--mat-sys-outline);
      border-radius: var(--mat-sys-corner-extra-small);
      background: var(--mat-sys-surface-container-lowest);
      color: var(--mat-sys-on-surface);
      font: var(--mat-sys-body-large);
    }

    .tf-job-priority-select:focus-visible {
      border-color: var(--mat-sys-primary);
      outline: 1px solid var(--mat-sys-primary);
    }

    .tf-job-priority-select[aria-invalid='true'] {
      border-color: var(--mat-sys-error);
    }
  `,
})
export class JobPrioritySelect implements FormValueControl<JobPriority | null> {
  readonly value = model<JobPriority | null>(null);
  readonly disabled = input(false);
  readonly invalid = input(false);
  readonly touched = input(false);
  readonly unset = input<string | null>(null);
  readonly describedBy = input<string | null>(null);
  readonly touch = output();

  protected readonly levels = JOB_PRIORITIES;
  protected readonly texts = PRIORITY_TEXT;

  protected choose(event: Event): void {
    const chosen = (event.target as HTMLSelectElement).value;
    this.value.set(JOB_PRIORITIES.find((level) => level === chosen) ?? null);
  }
}
