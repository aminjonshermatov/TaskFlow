import { PLATFORM_ID } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { THEME_STORAGE_KEY, ThemePreference } from './theme-preference';

describe('ThemePreference', () => {
  const root = document.documentElement;

  beforeEach(() => {
    localStorage.clear();
    root.removeAttribute('data-theme');
  });

  it('follows the system when nothing is stored', () => {
    expect(TestBed.inject(ThemePreference).mode()).toBe('system');
  });

  it('restores a stored mode', () => {
    localStorage.setItem(THEME_STORAGE_KEY, 'dark');
    expect(TestBed.inject(ThemePreference).mode()).toBe('dark');
  });

  it('ignores an unknown stored value', () => {
    localStorage.setItem(THEME_STORAGE_KEY, 'sepia');
    expect(TestBed.inject(ThemePreference).mode()).toBe('system');
  });

  it('applies and stores an explicit mode', () => {
    const preference = TestBed.inject(ThemePreference);

    preference.setMode('light');

    expect(preference.mode()).toBe('light');
    expect(root.getAttribute('data-theme')).toBe('light');
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('light');
  });

  it('returns to the system mode by clearing the attribute and the stored value', () => {
    const preference = TestBed.inject(ThemePreference);
    preference.setMode('dark');

    preference.setMode('system');

    expect(root.hasAttribute('data-theme')).toBe(false);
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBeNull();
  });

  it('applies a theme changed in another tab without writing it back', () => {
    const preference = TestBed.inject(ThemePreference);
    const setItem = vi.spyOn(Storage.prototype, 'setItem');

    window.dispatchEvent(new StorageEvent('storage', { key: THEME_STORAGE_KEY, newValue: 'dark' }));

    expect(preference.mode()).toBe('dark');
    expect(root.getAttribute('data-theme')).toBe('dark');
    expect(setItem).not.toHaveBeenCalled();
    setItem.mockRestore();
  });

  it('treats an unknown or removed value from another tab as the system mode', () => {
    const preference = TestBed.inject(ThemePreference);
    preference.setMode('light');

    window.dispatchEvent(
      new StorageEvent('storage', { key: THEME_STORAGE_KEY, newValue: 'sepia' }),
    );
    expect(preference.mode()).toBe('system');

    preference.setMode('dark');
    window.dispatchEvent(new StorageEvent('storage', { key: null, newValue: null }));
    expect(preference.mode()).toBe('system');
    expect(root.hasAttribute('data-theme')).toBe(false);
  });

  it('ignores changes to other keys', () => {
    const preference = TestBed.inject(ThemePreference);
    preference.setMode('light');

    window.dispatchEvent(new StorageEvent('storage', { key: 'something-else', newValue: 'dark' }));

    expect(preference.mode()).toBe('light');
  });

  it('stops listening when destroyed', () => {
    const preference = TestBed.inject(ThemePreference);
    TestBed.resetTestingModule();

    window.dispatchEvent(new StorageEvent('storage', { key: THEME_STORAGE_KEY, newValue: 'dark' }));

    expect(preference.mode()).toBe('system');
  });

  it('touches no window outside the browser', () => {
    localStorage.setItem(THEME_STORAGE_KEY, 'dark');
    TestBed.configureTestingModule({ providers: [{ provide: PLATFORM_ID, useValue: 'server' }] });
    const preference = TestBed.inject(ThemePreference);

    expect(preference.mode()).toBe('system');
    preference.setMode('light');
    expect(preference.mode()).toBe('light');
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('dark');
  });
});
