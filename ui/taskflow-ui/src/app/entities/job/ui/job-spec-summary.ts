import { Component, computed, inject, input } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { Clock } from '@core/time/clock';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import type { JobSpecTerms } from '../model/job-spec';

@Component({
  selector: 'tf-job-spec-summary',
  imports: [DateTimePipe],
  host: { class: 'tf-job-spec-summary' },
  template: `
    @if (startsNow()) {
      <span i18n="@@jobSpec.summary.now">Запустится сразу</span>
    } @else {
      <span i18n="@@jobSpec.summary.at">Запустится {{ terms().startAt | dateTime }}</span>
    }
    ·
    @if (terms().retry.maxAttempts > 1) {
      <span i18n="@@jobSpec.summary.retries"
        >до
        {terms().retry.maxAttempts, plural,
          one {{{ terms().retry.maxAttempts }} попытки}
          other {{{ terms().retry.maxAttempts }} попыток}
        }
        при {{ retryOn() }}, пауза {{ terms().retry.backoffSeconds }} с</span
      >
    } @else {
      <span i18n="@@jobSpec.summary.once">одна попытка, без ретраев</span>
    }
    ·
    <span i18n="@@jobSpec.summary.timeout">таймаут {{ terms().timeoutSeconds }} с</span>
  `,
  styles: `
    :host {
      display: block;
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-medium);
    }
  `,
})
export class JobSpecSummary {
  readonly terms = input.required<JobSpecTerms>();

  private readonly startAtMs = computed(() => {
    const startAt = this.terms().startAt;
    return startAt === null ? null : Date.parse(startAt);
  });
  private readonly now = toSignal(inject(Clock).now$, { initialValue: Date.now() });

  protected readonly startsNow = computed(() => {
    const startAt = this.startAtMs();
    return startAt === null || startAt <= this.now();
  });
  protected readonly retryOn = computed(() => this.terms().retry.retryOn.join(', '));
}
