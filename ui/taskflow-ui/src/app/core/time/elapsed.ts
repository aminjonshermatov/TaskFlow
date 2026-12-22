import { Component, computed, inject, input } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { Clock } from '@core/time/clock';
import { formatDuration } from '@shared/format/duration';

@Component({
  selector: 'tf-elapsed',
  host: { class: 'tf-elapsed' },
  template: `{{ text() }}`,
  styles: `
    :host {
      font-variant-numeric: tabular-nums;
    }
  `,
})
export class Elapsed {
  readonly from = input<string | null>(null);
  readonly to = input<string | null>(null);

  private readonly now = toSignal(inject(Clock).now$, { initialValue: Date.now() });

  protected readonly text = computed(() => {
    const from = this.from();
    if (from === null) {
      return '—';
    }
    const to = this.to();
    const end = to === null ? this.now() : Date.parse(to);
    return formatDuration(end - Date.parse(from));
  });
}
