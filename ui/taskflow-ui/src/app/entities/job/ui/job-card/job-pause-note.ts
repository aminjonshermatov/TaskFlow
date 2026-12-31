import { Component, computed, inject, input } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatIcon } from '@angular/material/icon';
import { Clock } from '@core/time/clock';
import { formatDuration } from '@shared/format/duration';

@Component({
  selector: 'tf-job-pause-note',
  imports: [MatIcon],
  host: { class: 'tf-job-pause-note' },
  template: `
    <mat-icon svgIcon="tf:pause" />
    <span i18n="@@jobCard.paused">Команда на паузе и продолжится сама через {{ left() }}.</span>
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      gap: 0.75rem;
      font-variant-numeric: tabular-nums;
    }

    mat-icon {
      flex: none;
    }
  `,
})
export class JobPauseNote {
  readonly until = input.required<string>();

  private readonly now = toSignal(inject(Clock).now$, { initialValue: Date.now() });
  protected readonly left = computed(() =>
    formatDuration(Math.max(0, Date.parse(this.until()) - this.now())),
  );
}
