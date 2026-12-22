import { isPlatformBrowser } from '@angular/common';
import {
  DOCUMENT,
  DestroyRef,
  Injectable,
  InjectionToken,
  PLATFORM_ID,
  inject,
  signal,
} from '@angular/core';

export const TAB_SIZES = [2, 4, 8] as const;
export const EDITOR_KEYMAPS = ['default', 'vim', 'emacs'] as const;

export type TabSize = (typeof TAB_SIZES)[number];
export type EditorKeymap = (typeof EDITOR_KEYMAPS)[number];

export interface EditorSettingsValue {
  readonly tabSize: TabSize;
  readonly indentWithTabs: boolean;
  readonly keymap: EditorKeymap;
  readonly autocomplete: boolean;
}

export const DEFAULT_EDITOR_SETTINGS: EditorSettingsValue = {
  tabSize: 4,
  indentWithTabs: true,
  keymap: 'default',
  autocomplete: true,
};

export const EDITOR_SETTINGS_KEY = 'tf.editor-settings';

const browserWindow = (): Window | null =>
  isPlatformBrowser(inject(PLATFORM_ID)) ? inject(DOCUMENT).defaultView : null;

export const EDITOR_SETTINGS_STORAGE = new InjectionToken<Storage | null>(
  'EDITOR_SETTINGS_STORAGE',
  {
    providedIn: 'root',
    factory: () => {
      try {
        return browserWindow()?.localStorage ?? null;
      } catch {
        return null;
      }
    },
  },
);

export const EDITOR_SETTINGS_EVENTS = new InjectionToken<EventTarget | null>(
  'EDITOR_SETTINGS_EVENTS',
  { providedIn: 'root', factory: browserWindow },
);

function oneOf<T>(allowed: readonly T[], value: unknown, fallback: T): T {
  return allowed.includes(value as T) ? (value as T) : fallback;
}

export function parseEditorSettings(raw: string | null): EditorSettingsValue {
  if (raw === null) {
    return DEFAULT_EDITOR_SETTINGS;
  }
  let stored: Partial<Record<keyof EditorSettingsValue, unknown>>;
  try {
    const parsed: unknown = JSON.parse(raw);
    stored = typeof parsed === 'object' && parsed !== null ? parsed : {};
  } catch {
    return DEFAULT_EDITOR_SETTINGS;
  }
  return {
    tabSize: oneOf(TAB_SIZES, stored.tabSize, DEFAULT_EDITOR_SETTINGS.tabSize),
    indentWithTabs:
      typeof stored.indentWithTabs === 'boolean'
        ? stored.indentWithTabs
        : DEFAULT_EDITOR_SETTINGS.indentWithTabs,
    keymap: oneOf(EDITOR_KEYMAPS, stored.keymap, DEFAULT_EDITOR_SETTINGS.keymap),
    autocomplete:
      typeof stored.autocomplete === 'boolean'
        ? stored.autocomplete
        : DEFAULT_EDITOR_SETTINGS.autocomplete,
  };
}

@Injectable({ providedIn: 'root' })
export class EditorSettings {
  private readonly storage = inject(EDITOR_SETTINGS_STORAGE);
  private readonly state = signal(this.read());

  readonly value = this.state.asReadonly();

  constructor() {
    const onStorage = (event: Event): void => {
      if (event instanceof StorageEvent && event.key === EDITOR_SETTINGS_KEY) {
        this.state.set(parseEditorSettings(event.newValue));
      }
    };
    const events = inject(EDITOR_SETTINGS_EVENTS);
    events?.addEventListener('storage', onStorage);
    inject(DestroyRef).onDestroy(() => {
      events?.removeEventListener('storage', onStorage);
    });
  }

  update(change: Partial<EditorSettingsValue>): void {
    const next = { ...this.state(), ...change };
    this.state.set(next);
    try {
      this.storage?.setItem(EDITOR_SETTINGS_KEY, JSON.stringify(next));
    } catch {
      return;
    }
  }

  private read(): EditorSettingsValue {
    try {
      return parseEditorSettings(this.storage?.getItem(EDITOR_SETTINGS_KEY) ?? null);
    } catch {
      return DEFAULT_EDITOR_SETTINGS;
    }
  }
}
