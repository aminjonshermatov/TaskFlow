import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideIcons } from '@core/icons/icons';
import { App } from './app';

describe('App shell', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideIcons()] });
  });

  it('links to every top-level page', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    const hrefs = Array.from(element.querySelectorAll('mat-nav-list a'), (link) =>
      link.getAttribute('href'),
    );
    expect(hrefs).toEqual(['/jobs', '/jobs/new', '/workers']);
  });

  it('has a theme toggle and a router outlet', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('tf-theme-toggle button')).not.toBeNull();
    expect(element.querySelector('main router-outlet')).not.toBeNull();
  });
});
