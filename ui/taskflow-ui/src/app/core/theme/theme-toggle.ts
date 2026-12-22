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

const MODE_LABELS: Record<ThemeMode, string> = {
  system: $localize`:@@theme.system:Тема: как в системе (нажмите, чтобы переключить)`,
  light: $localize`:@@theme.light:Тема: светлая (нажмите, чтобы переключить)`,
  dark: $localize`:@@theme.dark:Тема: тёмная (нажмите, чтобы переключить)`,
};

@Component({
  selector: 'tf-theme-toggle',
  imports: [MatIconButton, MatIcon],
  template: `
    <button
      matIconButton
      type="button"
      [attr.aria-label]="label()"
      [title]="label()"
      (click)="cycle()"
    >
      <mat-icon [svgIcon]="icon()" />
    </button>
  `,
})
export class ThemeToggle {
  private readonly preference = inject(ThemePreference);

  protected readonly icon = computed(() => MODE_ICONS[this.preference.mode()]);
  protected readonly label = computed(() => MODE_LABELS[this.preference.mode()]);

  protected cycle(): void {
    this.preference.setMode(NEXT_MODE[this.preference.mode()]);
  }
}
