import { TestBed } from '@angular/core/testing';
import {
  DEFAULT_EDITOR_SETTINGS,
  EDITOR_SETTINGS_KEY,
  EDITOR_SETTINGS_STORAGE,
  EditorSettings,
  parseEditorSettings,
} from './editor-settings';

describe('editor settings', () => {
  it('falls back to defaults for missing, broken or unknown values', () => {
    expect(parseEditorSettings(null)).toEqual(DEFAULT_EDITOR_SETTINGS);
    expect(parseEditorSettings('{not json')).toEqual(DEFAULT_EDITOR_SETTINGS);
    expect(parseEditorSettings('{"tabSize":3,"keymap":"nano","autocomplete":"yes"}')).toEqual(
      DEFAULT_EDITOR_SETTINGS,
    );
  });

  it('keeps valid stored values', () => {
    expect(
      parseEditorSettings(
        '{"tabSize":2,"indentWithTabs":false,"keymap":"vim","autocomplete":false}',
      ),
    ).toEqual({ tabSize: 2, indentWithTabs: false, keymap: 'vim', autocomplete: false });
  });

  describe('service', () => {
    let storage: Map<string, string>;

    beforeEach(() => {
      storage = new Map([[EDITOR_SETTINGS_KEY, '{"tabSize":8}']]);
      TestBed.configureTestingModule({
        providers: [
          {
            provide: EDITOR_SETTINGS_STORAGE,
            useValue: {
              getItem: (key: string) => storage.get(key) ?? null,
              setItem: (key: string, value: string) => storage.set(key, value),
            },
          },
        ],
      });
    });

    it('reads stored settings and saves every change', () => {
      const settings = TestBed.inject(EditorSettings);
      expect(settings.value().tabSize).toBe(8);

      settings.update({ keymap: 'emacs' });

      expect(settings.value().keymap).toBe('emacs');
      expect(JSON.parse(storage.get(EDITOR_SETTINGS_KEY) ?? '{}')).toMatchObject({
        tabSize: 8,
        keymap: 'emacs',
      });
    });

    it('follows changes made in another tab', () => {
      const settings = TestBed.inject(EditorSettings);

      window.dispatchEvent(
        new StorageEvent('storage', {
          key: EDITOR_SETTINGS_KEY,
          newValue: '{"tabSize":2,"autocomplete":false}',
        }),
      );

      expect(settings.value()).toMatchObject({ tabSize: 2, autocomplete: false });
    });
  });
});
