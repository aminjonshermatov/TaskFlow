import { TestBed } from '@angular/core/testing';
import { provideIcons } from '@core/icons/icons';
import { ThemePreference } from './theme-preference';
import { THEME_HINTS, THEME_NAMES, ThemeToggle } from './theme-toggle';

describe('ThemeToggle', () => {
  beforeEach(() => {
    localStorage.clear();
    document.documentElement.removeAttribute('data-theme');
    TestBed.configureTestingModule({ providers: [provideIcons()] });
  });

  it('cycles system → light → dark → system', async () => {
    const fixture = TestBed.createComponent(ThemeToggle);
    const preference = TestBed.inject(ThemePreference);
    const button = (fixture.nativeElement as HTMLElement).querySelector('button');
    await fixture.whenStable();

    const seen: string[] = [];
    for (let i = 0; i < 3; i++) {
      button?.click();
      await fixture.whenStable();
      seen.push(preference.mode());
    }

    expect(seen).toEqual(['light', 'dark', 'system']);
  });

  it('names the button once, by the current mode, with a hint but no title', async () => {
    const fixture = TestBed.createComponent(ThemeToggle);
    TestBed.inject(ThemePreference).setMode('dark');
    await fixture.whenStable();

    const button = (fixture.nativeElement as HTMLElement).querySelector('button');
    expect(button?.getAttribute('aria-label')).toBe(THEME_NAMES.dark);
    expect(button?.getAttribute('data-hint')).toBe(THEME_HINTS.dark);
    expect(THEME_HINTS.dark).not.toBe(THEME_NAMES.dark);
    expect(button?.hasAttribute('title')).toBe(false);
    expect(button?.getAttribute('data-mode')).toBe('dark');
    expect(button?.querySelector('mat-icon')?.getAttribute('data-mat-icon-name')).toBe('dark_mode');
  });
});
