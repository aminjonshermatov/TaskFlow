import { Component, computed, inject, input } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { Clock } from '@core/time/clock';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import type { JobSpecTerms } from '../model/job-spec';
import { JobRetryPolicy } from './job-retry-policy';
import { NumberPipe } from '@shared/format/number.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';

@Component({
  selector: 'tf-job-spec-summary',
  imports: [DateTimePipe, JobRetryPolicy, NumberPipe, TimeTitlePipe],
  host: { class: 'tf-job-spec-summary' },
  template: `
    @if (startUnset()) {
      <span class="tf-job-spec-summary__unset" i18n="@@jobSpec.summary.unset"
        >Время запуска не задано</span
      >
    } @else if (startsNow()) {
      <span class="tf-job-spec-summary__now" i18n="@@jobSpec.summary.now">Запустится сразу</span>
    } @else {
      <span
        class="tf-job-spec-summary__at"
        i18n="@@jobSpec.summary.at"
        [title]="terms().startAt | timeTitle"
        >Запустится {{ terms().startAt | dateTime }}</span
      >
    }
    ·
    <tf-job-retry-policy [retry]="terms().retry" />
    ·
    <span class="tf-job-spec-summary__timeout" i18n="@@jobSpec.summary.timeout"
      >таймаут {{ terms().timeoutSeconds | tfNumber }} с</span
    >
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
  readonly startUnset = input(false);

  private readonly startAtMs = computed(() => {
    const startAt = this.terms().startAt;
    return startAt === null ? null : Date.parse(startAt);
  });
  private readonly now = toSignal(inject(Clock).now$, { initialValue: Date.now() });

  protected readonly startsNow = computed(() => {
    const startAt = this.startAtMs();
    return startAt === null || startAt <= this.now();
  });
}
