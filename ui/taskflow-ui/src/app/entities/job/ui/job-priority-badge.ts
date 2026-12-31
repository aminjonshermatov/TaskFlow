import { Component, computed, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';
import { type JobPriority, PRIORITY_TEXT } from '../model/job-priority';

@Component({
  selector: 'tf-job-priority-badge',
  imports: [MatIcon],
  template: `
    @let level = priority();
    @if (level !== 'normal') {
      <span
        class="tf-job-priority"
        [class.tf-job-priority--high]="level === 'high'"
        [class.tf-job-priority--low]="level === 'low'"
      >
        <mat-icon
          class="tf-job-priority__icon"
          [svgIcon]="level === 'high' ? 'tf:keyboard_arrow_up' : 'tf:keyboard_arrow_down'"
        />
        @if (labeled()) {
          <span>{{ text() }}</span>
        } @else {
          <span i18n="@@priority.badge">{{ text() }} приоритет</span>
        }
      </span>
    }
  `,
  styles: `
    :host {
      display: inline-flex;
      align-items: center;
    }

    :host(:empty) {
      display: none;
    }

    .tf-job-priority {
      display: inline-flex;
      align-items: center;
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-label-medium);
      white-space: nowrap;
    }

    .tf-job-priority--high {
      color: var(--mat-sys-primary);
    }

    .tf-job-priority__icon {
      flex: none;
      width: 1rem;
      height: 1rem;
      margin-right: 0.125rem;
    }
  `,
})
export class JobPriorityBadge {
  readonly priority = input.required<JobPriority>();
  readonly labeled = input(false);

  protected readonly text = computed(() => PRIORITY_TEXT[this.priority()]);
}
