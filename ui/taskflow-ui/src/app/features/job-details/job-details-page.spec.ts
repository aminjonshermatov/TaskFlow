import { Component } from '@angular/core';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DeferBlockBehavior, TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { APP_CONFIG } from '@core/config/app-config';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { provideIcons } from '@core/icons/icons';
import { JobEvents } from '@entities/job/data/job-events';
import { jobFixture } from '@entities/job/testing/job-fixtures';
import { Subject } from 'rxjs';

@Component({ template: '' })
class ListStub {}

const ID = '0194f3a2-0000-7000-8000-0000000000d1';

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
});
