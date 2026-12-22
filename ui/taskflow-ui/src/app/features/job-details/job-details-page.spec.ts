import { Component } from '@angular/core';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DeferBlockBehavior, TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { Router, TitleStrategy, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { APP_CONFIG } from '@core/config/app-config';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { provideIcons } from '@core/icons/icons';
import { AppTitleStrategy } from '@core/routing/app-title-strategy';
import { JobEvents } from '@entities/job/data/job-events';
import { JobsStore } from '@entities/job/data/jobs.store';
import { jobFixture } from '@entities/job/testing/job-fixtures';
import { Subject } from 'rxjs';
import { TAB_TITLE_MAX, graphemes, tabTitle } from './job-details-page';

@Component({ template: '' })
class ListStub {}

const ID = '0194f3a2-0000-7000-8000-0000000000d1';
const OTHER = '0194f3a2-0000-7000-8000-0000000000d2';

describe('JobDetailsPage', () => {
  let backend: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      deferBlockBehavior: DeferBlockBehavior.Manual,
      providers: [
        provideRouter(
          [
            { path: 'jobs/:id', loadChildren: () => import('./job-details.routes') },
            { path: 'jobs', component: ListStub },
          ],
          withComponentInputBinding(),
        ),
        { provide: TitleStrategy, useClass: AppTitleStrategy },
        provideTaskFlowHttp(),
        provideHttpClientTesting(),
        provideIcons(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 5_000 },
        },
        { provide: JobEvents, useValue: { updates$: new Subject(), opened$: new Subject() } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    backend.verify();
  });

  async function backButton(harness: RouterTestingHarness): Promise<void> {
    backend.expectOne(`/api/jobs/${ID}`).flush({ ...jobFixture({ id: ID }), attempts: [] });
    await harness.fixture.whenStable();
    harness.routeNativeElement?.querySelector<HTMLButtonElement>('button')?.click();
    await new Promise((resolve) => setTimeout(resolve, 20));
    await harness.fixture.whenStable();
  }

  it('passes the route id to the card and goes to the list when opened directly', async () => {
    const harness = await RouterTestingHarness.create(`/jobs/${ID}`);

    await backButton(harness);

    expect(TestBed.inject(Router).url).toBe('/jobs');
  });

  it('returns to where the user came from, keeping the list query', async () => {
    const harness = await RouterTestingHarness.create('/jobs?status=failed');
    TestBed.inject(Router).setUpLocationChangeListener();
    await harness.navigateByUrl(`/jobs/${ID}`);

    await backButton(harness);

    expect(TestBed.inject(Router).url).toBe('/jobs?status=failed');
  });

  it('names the tab after the command once the job is loaded', async () => {
    const harness = await RouterTestingHarness.create(`/jobs/${ID}`);
    const title = TestBed.inject(Title);
    expect(title.getTitle()).toBe('Job · TaskFlow');

    backend
      .expectOne(`/api/jobs/${ID}`)
      .flush({ ...jobFixture({ id: ID, command: 'sleep 5' }), attempts: [] });
    await harness.fixture.whenStable();

    expect(title.getTitle()).toBe('sleep 5 · TaskFlow');

    const setTitle = vi.spyOn(title, 'setTitle');
    TestBed.inject(JobsStore).upsert([jobFixture({ id: OTHER, command: 'echo other' })]);
    await harness.fixture.whenStable();
    expect(setTitle).not.toHaveBeenCalled();
  });
});

describe('tabTitle', () => {
  it('takes the first non-empty line of the command', () => {
    expect(tabTitle('\n  echo a  \necho b', ID)).toBe('echo a');
  });

  it('shortens a long command with an ellipsis', () => {
    const title = tabTitle('x'.repeat(TAB_TITLE_MAX + 10), ID);
    expect(title).toHaveLength(TAB_TITLE_MAX);
    expect(title.endsWith('…')).toBe(true);
  });

  it('never cuts a character in half, composed emoji included', () => {
    const family = '👨‍👩‍👧';
    const title = tabTitle(`${'x'.repeat(TAB_TITLE_MAX - 2)}${family}🚀🚀`, ID);
    expect(graphemes(title)).toHaveLength(TAB_TITLE_MAX);
    expect(title).toBe(`${'x'.repeat(TAB_TITLE_MAX - 2)}${family}…`);
  });

  it('falls back to the end of the id for a blank command', () => {
    expect(tabTitle('  \n ', ID)).toBe(ID.slice(-8));
  });
});
