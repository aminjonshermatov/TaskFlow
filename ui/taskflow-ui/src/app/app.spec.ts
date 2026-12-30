import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { provideIcons } from '@core/icons/icons';
import { App } from './app';

@Component({ template: '' })
class EmptyPage {}

describe('App shell', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'jobs/new', component: EmptyPage },
          { path: 'jobs/:id', component: EmptyPage },
          { path: 'jobs', component: EmptyPage },
          { path: 'runs/:id', component: EmptyPage },
          { path: 'runs', component: EmptyPage },
          { path: 'workers', component: EmptyPage },
        ]),
        provideIcons(),
      ],
    });
  });

  async function activeNavItemsAt(url: string): Promise<(string | null)[]> {
    const fixture = TestBed.createComponent(App);
    await TestBed.inject(Router).navigateByUrl(url);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    return Array.from(element.querySelectorAll('mat-nav-list a.mdc-list-item--activated'), (link) =>
      link.getAttribute('href'),
    );
  }

  it('links to every top-level page', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    const hrefs = Array.from(element.querySelectorAll('mat-nav-list a'), (link) =>
      link.getAttribute('href'),
    );
    expect(hrefs).toEqual([
      '/jobs',
      '/jobs/new',
      '/runs',
      '/templates',
      '/schedules',
      '/resources',
      '/workers',
    ]);
  });

  it.each([
    ['/jobs', ['/jobs']],
    ['/jobs?status=running&after=0194f3a2', ['/jobs']],
    ['/jobs/0194f3a2-7c1e-7b55-9a0e-2b7f0c9d4e11', ['/jobs']],
    ['/jobs/new', ['/jobs/new']],
    ['/runs', ['/runs']],
    ['/runs/0194f3a2-7c1e-7b55-9a0e-2b7f0c9d4e11', ['/runs']],
    ['/workers', ['/workers']],
  ])('highlights the right menu item at %s', async (url, expected) => {
    expect(await activeNavItemsAt(url)).toEqual(expected);
  });

  it('has a theme toggle and a router outlet', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('tf-theme-toggle button')).not.toBeNull();
    expect(element.querySelector('main router-outlet')).not.toBeNull();
  });
});
