import { DOCUMENT, DestroyRef, Injectable, inject, signal } from '@angular/core';

export type ThemeMode = 'system' | 'light' | 'dark';

export const THEME_STORAGE_KEY = 'tf-theme';
const THEME_ATTRIBUTE = 'data-theme';

export function parseThemeMode(stored: string | null | undefined): ThemeMode {
  return stored === 'light' || stored === 'dark' ? stored : 'system';
}

@Injectable({ providedIn: 'root' })
export class ThemePreference {
  private readonly document = inject(DOCUMENT);
  private readonly modeState = signal<ThemeMode>(this.readStoredMode());

  readonly mode = this.modeState.asReadonly();

  constructor() {
    const view = this.document.defaultView;
    const onStorage = (event: StorageEvent): void => {
      if (event.key === THEME_STORAGE_KEY || event.key === null) {
        this.apply(parseThemeMode(event.newValue));
      }
    };
    view?.addEventListener('storage', onStorage);
    inject(DestroyRef).onDestroy(() => {
      view?.removeEventListener('storage', onStorage);
    });
  }

  setMode(mode: ThemeMode): void {
    this.apply(mode);
    this.writeStoredMode(mode);
  }

  private apply(mode: ThemeMode): void {
    this.modeState.set(mode);
    const root = this.document.documentElement;
    if (mode === 'system') {
      root.removeAttribute(THEME_ATTRIBUTE);
    } else {
      root.setAttribute(THEME_ATTRIBUTE, mode);
    }
  }

  private readStoredMode(): ThemeMode {
    try {
      return parseThemeMode(this.document.defaultView?.localStorage.getItem(THEME_STORAGE_KEY));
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
