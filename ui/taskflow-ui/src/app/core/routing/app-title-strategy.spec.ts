import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { TitleStrategy, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AppTitleStrategy, PageTitle, titleFromPage } from './app-title-strategy';

@Component({ template: '' })
class EmptyPage {}

const detail = signal<string | null>(null);

@Component({ template: '' })
class DetailedPage {
  constructor() {
    titleFromPage(detail);
  }
}

describe('AppTitleStrategy', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'workers', title: 'Workers', component: EmptyPage },
          { path: 'untitled', component: EmptyPage },
          { path: 'detailed', title: 'Job', component: DetailedPage },
        ]),
        { provide: TitleStrategy, useClass: AppTitleStrategy },
      ],
    });
  });

  it('appends the app name to the page title', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/workers');
    expect(TestBed.inject(Title).getTitle()).toBe('Workers · TaskFlow');
  });

  it('falls back to the app name for pages without a title', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/untitled');
    expect(TestBed.inject(Title).getTitle()).toBe('TaskFlow');
  });

  it('lets a page refine its title and restores the route title when it leaves', async () => {
    const title = TestBed.inject(Title);
    detail.set(null);
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/detailed');
    expect(title.getTitle()).toBe('Job · TaskFlow');

    detail.set('echo hi');
    await harness.fixture.whenStable();
    expect(title.getTitle()).toBe('echo hi · TaskFlow');

    detail.set(null);
    await harness.fixture.whenStable();
    expect(title.getTitle()).toBe('Job · TaskFlow');

    detail.set('echo hi');
    await harness.fixture.whenStable();
    await harness.navigateByUrl('/workers');
    expect(title.getTitle()).toBe('Workers · TaskFlow');
  });

  it('lets only the page that set the title clear it', () => {
    const page = TestBed.inject(PageTitle);
    const releaseOld = page.set('old');
    const releaseNew = page.set('new');

    releaseOld();
    expect(page.detail()).toBe('new');

    releaseNew();
    expect(page.detail()).toBeNull();
  });
});
