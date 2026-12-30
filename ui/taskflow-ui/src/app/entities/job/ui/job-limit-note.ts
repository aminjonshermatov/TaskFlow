import { Component, computed, inject, input } from '@angular/core';
import { FORMAT_NUMBER } from '@shared/format/number';
import { type LimitRange, excessOf, formatRange } from '../model/worker-limits';

@Component({
  selector: 'tf-job-limit-note',
  host: { class: 'tf-job-limit-note' },
  template: `
    <p i18n="@@jobSpec.limit.ceiling">Максимум на воркерах: {{ ceilingText() }}</p>
    <div role="status">
      @switch (excess()) {
        @case ('all-workers') {
          <p
            class="tf-job-limit-note__warning tf-job-limit-note__warning--all"
            i18n="@@jobSpec.limit.aboveAll"
          >
            Больше максимума всех живых воркеров: job завершится ошибкой, не запустившись.
          </p>
        }
        @case ('some-workers') {
          <p
            class="tf-job-limit-note__warning tf-job-limit-note__warning--some"
            i18n="@@jobSpec.limit.aboveSome"
          >
            Больше максимума части воркеров: если job попадёт на такой, он завершится ошибкой.
          </p>
        }
      }
    </div>
  `,
  styles: `
    :host {
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-small);
    }

    p {
      margin: 0;
    }

    .tf-job-limit-note__warning {
      margin-top: 0.25rem;
      color: var(--mat-sys-error);
    }
  `,
})
export class JobLimitNote {
  readonly ceiling = input.required<LimitRange>();
  readonly value = input.required<number | null>();

  private readonly format = inject(FORMAT_NUMBER);
  protected readonly ceilingText = computed(() => formatRange(this.ceiling(), this.format));
  protected readonly excess = computed(() => excessOf(this.value(), this.ceiling()));
}
