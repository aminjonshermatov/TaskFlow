import { Component, inject } from '@angular/core';
import { LoadingIndicator } from '@core/http/loading-indicator';

@Component({
  selector: 'tf-loading-bar',
  template: '',
  host: {
    role: 'progressbar',
    '[attr.aria-label]': 'label',
    '[attr.aria-hidden]': '!active()',
    '[class.tf-loading-bar--active]': 'active()',
  },
  styles: `
    :host {
      position: absolute;
      inset: auto 0 0 0;
      height: 3px;
      overflow: hidden;
      opacity: 0;
      pointer-events: none;
      transition: opacity 120ms ease-out;
    }

    :host(.tf-loading-bar--active) {
      opacity: 1;
      transition-delay: 150ms;
    }

    :host::before {
      content: '';
      position: absolute;
      inset: 0;
      width: 40%;
      background: var(--mat-sys-primary);
    }

    :host(.tf-loading-bar--active)::before {
      animation: tf-loading 1.2s ease-in-out infinite;
    }

    @keyframes tf-loading {
      from {
        transform: translateX(-100%);
      }
      to {
        transform: translateX(250%);
      }
    }

    @media (prefers-reduced-motion: reduce) {
      :host::before,
      :host(.tf-loading-bar--active)::before {
        width: 100%;
        animation: none;
      }
    }
  `,
})
export class LoadingBar {
  protected readonly active = inject(LoadingIndicator).active;
  protected readonly label = $localize`:@@loading.label:Загрузка`;
}
