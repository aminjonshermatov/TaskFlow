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
});
