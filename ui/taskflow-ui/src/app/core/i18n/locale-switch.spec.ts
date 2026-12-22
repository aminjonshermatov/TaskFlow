import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import {
  LOCALE_COOKIE,
  LOCALE_SITE,
  type LocaleSite,
  LocaleSwitch,
  localeSite,
} from './locale-switch';

@Component({ imports: [LocaleSwitch], template: '<tf-locale-switch />' })
class Page {}

describe('localeSite', () => {
  it.each([
    ['https://host/ru/', 'ru', { root: '/', current: 'ru' }],
    ['https://host/app/en/', 'en-US', { root: '/app/', current: 'en' }],
    ['https://host/', 'ru', null],
    ['https://host/en/', 'ru', null],
    ['https://host/de/', 'de', null],
  ])('reads %s with locale %s', (baseUri, localeId, expected) => {
    expect(localeSite(baseUri, localeId)).toEqual(expected);
  });
});

describe('LocaleSwitch', () => {
  function setUp(site: LocaleSite | null): void {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'jobs', component: Page },
          { path: 'workers', component: Page },
        ]),
        { provide: LOCALE_SITE, useValue: site },
      ],
    });
  }

  const link = (harness: RouterTestingHarness): HTMLAnchorElement | null =>
    harness.routeNativeElement?.querySelector('a') ?? null;

  afterEach(() => {
    document.cookie = `${LOCALE_COOKIE}=; path=/; max-age=0`;
  });

  it('links to the same page and query in the other locale', async () => {
    setUp({ root: '/', current: 'ru' });
    const harness = await RouterTestingHarness.create('/jobs?status=failed');

    const anchor = link(harness);
    expect(anchor?.getAttribute('href')).toBe('/en/jobs?status=failed');
    expect(anchor?.getAttribute('lang')).toBe('en');
    expect(anchor?.getAttribute('hreflang')).toBe('en');
    expect(anchor?.dataset['locale']).toBe('en');
    expect(anchor?.getAttribute('aria-label')).toContain(anchor?.textContent.trim() ?? '?');

    await harness.navigateByUrl('/workers');
    expect(link(harness)?.getAttribute('href')).toBe('/en/workers');
  });

  it('remembers the chosen locale in a cookie the gateway can read', async () => {
    setUp({ root: '/', current: 'en' });
    const harness = await RouterTestingHarness.create('/jobs');
    const anchor = link(harness);
    anchor?.addEventListener('click', (event) => {
      event.preventDefault();
    });

    anchor?.click();

    expect(anchor?.getAttribute('href')).toBe('/ru/jobs');
    expect(document.cookie).toContain(`${LOCALE_COOKIE}=ru`);
  });

  it('remembers the locale when the link is opened with the middle button', async () => {
    setUp({ root: '/', current: 'ru' });
    const harness = await RouterTestingHarness.create('/jobs');

    link(harness)?.dispatchEvent(new MouseEvent('auxclick', { button: 1, bubbles: true }));

    expect(document.cookie).toContain(`${LOCALE_COOKIE}=en`);
  });

  it('is hidden when the app is not served under a locale path', async () => {
    setUp(null);
    const harness = await RouterTestingHarness.create('/jobs');

    expect(link(harness)).toBeNull();
  });
});
