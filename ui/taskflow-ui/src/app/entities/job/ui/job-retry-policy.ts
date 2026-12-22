import { Component, computed, input } from '@angular/core';
import type { JobRetry } from '../model/job-spec';
import { NumberPipe } from '@shared/format/number.pipe';

@Component({
  imports: [NumberPipe],
  selector: 'tf-job-retry-policy',
  template: `
    @if (retry().maxAttempts > 1) {
      <span class="tf-job-retry-policy__retries" i18n="@@jobRetry.retries"
        >до
        {retry().maxAttempts, plural,
          one {{{ retry().maxAttempts | tfNumber }} попытки}
          other {{{ retry().maxAttempts | tfNumber }} попыток}
        }
        при {{ reasons() }}, пауза {{ retry().backoffSeconds | tfNumber }} с</span
      >
    } @else {
      <span class="tf-job-retry-policy__once" i18n="@@jobRetry.once"
        >одна попытка, без ретраев</span
      >
    }
  `,
})
export class JobRetryPolicy {
  readonly retry = input.required<JobRetry>();

  protected readonly reasons = computed(() => this.retry().retryOn.join(', '));
}
