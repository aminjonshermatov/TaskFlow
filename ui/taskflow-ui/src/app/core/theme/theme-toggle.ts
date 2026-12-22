import { Component, computed, inject } from '@angular/core';
import { MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { type ThemeMode, ThemePreference } from './theme-preference';

const NEXT_MODE: Record<ThemeMode, ThemeMode> = {
  system: 'light',
  light: 'dark',
  dark: 'system',
};

const MODE_ICONS: Record<ThemeMode, string> = {
  system: 'tf:brightness_auto',
  light: 'tf:light_mode',
  dark: 'tf:dark_mode',
};

export const THEME_LABELS: Record<ThemeMode, string> = {
  system: $localize`:@@theme.system:Тема: как в системе. Нажмите, чтобы переключить`,
  light: $localize`:@@theme.light:Тема: светлая. Нажмите, чтобы переключить`,
  dark: $localize`:@@theme.dark:Тема: тёмная. Нажмите, чтобы переключить`,
};

@Component({
  selector: 'tf-theme-toggle',
  imports: [MatIconButton, MatIcon],
  template: `
    <button
      matIconButton
      type="button"
      class="tf-theme-toggle"
      [attr.aria-label]="label()"
      [attr.data-hint]="label()"
      [attr.data-mode]="mode()"
      (click)="cycle()"
    >
      <mat-icon [svgIcon]="icon()" />
    </button>
  `,
  styles: `
    .tf-theme-toggle {
      position: relative;
    }

    .tf-theme-toggle::after {
      position: absolute;
      top: 50%;
      right: calc(100% + 0.25rem);
      transform: translateY(-50%);
      z-index: 10;
      padding: 0.25rem 0.5rem;
      border-radius: var(--mat-sys-corner-extra-small);
      background: var(--mat-sys-inverse-surface);
      color: var(--mat-sys-inverse-on-surface);
      font: var(--mat-sys-body-small);
      white-space: nowrap;
      content: attr(data-hint);
      opacity: 0;
      pointer-events: none;
      transition: opacity 150ms ease 300ms;
    }

    .tf-theme-toggle:hover::after,
    .tf-theme-toggle:focus-visible::after {
      opacity: 1;
    }
  `,
})
export class ThemeToggle {
  private readonly preference = inject(ThemePreference);

  protected readonly mode = this.preference.mode;
  protected readonly icon = computed(() => MODE_ICONS[this.preference.mode()]);
  protected readonly label = computed(() => THEME_LABELS[this.preference.mode()]);

  protected cycle(): void {
    this.preference.setMode(NEXT_MODE[this.preference.mode()]);
  }
}
