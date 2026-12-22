import { DOCUMENT, Injectable, inject, signal } from '@angular/core';

export type ThemeMode = 'system' | 'light' | 'dark';

export const THEME_STORAGE_KEY = 'tf-theme';
const THEME_ATTRIBUTE = 'data-theme';

@Injectable({ providedIn: 'root' })
export class ThemePreference {
  private readonly document = inject(DOCUMENT);
  private readonly modeState = signal<ThemeMode>(this.readStoredMode());

  readonly mode = this.modeState.asReadonly();

  setMode(mode: ThemeMode): void {
    this.modeState.set(mode);
    const root = this.document.documentElement;
    if (mode === 'system') {
      root.removeAttribute(THEME_ATTRIBUTE);
    } else {
      root.setAttribute(THEME_ATTRIBUTE, mode);
    }
    this.writeStoredMode(mode);
  }

  private readStoredMode(): ThemeMode {
    try {
      const stored = this.document.defaultView?.localStorage.getItem(THEME_STORAGE_KEY);
      return stored === 'light' || stored === 'dark' ? stored : 'system';
    } catch {
      return 'system';
    }
  }

  private writeStoredMode(mode: ThemeMode): void {
    try {
      const storage = this.document.defaultView?.localStorage;
      if (mode === 'system') {
        storage?.removeItem(THEME_STORAGE_KEY);
      } else {
        storage?.setItem(THEME_STORAGE_KEY, mode);
      }
    } catch {}
  }
}
