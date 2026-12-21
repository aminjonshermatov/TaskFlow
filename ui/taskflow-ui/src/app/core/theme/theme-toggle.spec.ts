import { TestBed } from '@angular/core/testing';
import { provideIcons } from '@core/icons/icons';
import { ThemePreference } from './theme-preference';
import { ThemeToggle } from './theme-toggle';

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

  it('describes the current mode for screen readers', async () => {
    const fixture = TestBed.createComponent(ThemeToggle);
    TestBed.inject(ThemePreference).setMode('dark');
    await fixture.whenStable();

    const button = (fixture.nativeElement as HTMLElement).querySelector('button');
    expect(button?.getAttribute('aria-label')).toContain('тёмная');
    expect(button?.getAttribute('title')).toBe(button?.getAttribute('aria-label'));
  });
});
