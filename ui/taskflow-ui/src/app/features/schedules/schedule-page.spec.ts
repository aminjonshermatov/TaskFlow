import { Component } from '@angular/core';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { APP_CONFIG } from '@core/config/app-config';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { provideIcons } from '@core/icons/icons';
import { Notifier } from '@core/notifications/notifier';
import { fireFixture, triggerFixture } from '@entities/trigger/testing/trigger-fixtures';
import { FIRES_PAGE_SIZE } from './schedule.store';

@Component({ template: '' })
class Stub {}

const ID = triggerFixture().id;

describe('SchedulePage', () => {
  let backend: HttpTestingController;
  let notifier: { error: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    notifier = { error: vi.fn() };
    TestBed.configureTestingModule({
      providers: [
        provideRouter(
          [
            { path: 'schedules', loadChildren: () => import('./schedules.routes') },
            { path: 'jobs/:id', component: Stub },
            { path: 'runs/:id', component: Stub },
          ],
          withComponentInputBinding(),
        ),
        provideTaskFlowHttp(),
        provideHttpClientTesting(),
        provideIcons(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 60_000 },
        },
        { provide: Notifier, useValue: notifier },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    document.querySelectorAll('.cdk-overlay-container').forEach((overlay) => {
      overlay.remove();
    });
  });

  async function open(
    fires = [fireFixture('f-3'), fireFixture('f-2'), fireFixture('f-1')],
    nextAfter: string | null = null,
  ) {
    const harness = await RouterTestingHarness.create(`/schedules/${ID}`);
    await new Promise((resolve) => setTimeout(resolve));
    backend.expectOne(`/api/triggers/${ID}`).flush(triggerFixture());
    backend
      .expectOne((request) => request.url === `/api/triggers/${ID}/fires`)
      .flush({ items: fires, nextAfter });
    await harness.fixture.whenStable();
    const root = (): HTMLElement => harness.routeNativeElement ?? document.body;
    return { harness, root, settle: () => harness.fixture.whenStable() };
  }

  it('lists fires with their outcome, missed count and a link to what they created', async () => {
    const { root } = await open([
      fireFixture('f-3', { jobId: 'job-3', missed: 4 }),
      fireFixture('f-2', { outcome: 'skipped_overlap', jobId: null }),
      fireFixture('f-1', { outcome: 'failed', jobId: null, error: 'Input gone.' }),
      fireFixture('f-0', { jobId: null, runId: 'run-0' }),
    ]);

    const rows = [...root().querySelectorAll('.tf-schedule__row:not(.tf-schedule__row--head)')];
    expect(
      rows.map((row) =>
        [...(row.querySelector('.tf-schedule__outcome')?.classList ?? [])].find((name) =>
          name.startsWith('tf-schedule__outcome--'),
        ),
      ),
    ).toEqual([
      'tf-schedule__outcome--created',
      'tf-schedule__outcome--skipped_overlap',
      'tf-schedule__outcome--failed',
      'tf-schedule__outcome--created',
    ]);
    expect(rows.map((row) => row.querySelector('.tf-schedule__missed') !== null)).toEqual([
      true,
      false,
      false,
      false,
    ]);
    expect(rows.map((row) => row.querySelector('a')?.getAttribute('href') ?? null)).toEqual([
      '/jobs/job-3',
      null,
      null,
      '/runs/run-0',
    ]);
    expect(rows[2]?.querySelector('.tf-schedule__error')?.textContent).toBe('Input gone.');
    expect(root().querySelectorAll('.tf-schedule__next li')).toHaveLength(2);
  });

  it('loads older fires after the last one', async () => {
    const { root, settle } = await open([fireFixture('f-9')], 'f-9');

    root().querySelector<HTMLButtonElement>('.tf-schedule__more')?.click();
    root().querySelector<HTMLButtonElement>('.tf-schedule__more')?.click();
    const more = backend.expectOne((request) => request.url === `/api/triggers/${ID}/fires`);
    expect(more.request.params.get('after')).toBe('f-9');
    expect(more.request.params.get('limit')).toBe(String(FIRES_PAGE_SIZE));
    more.flush({ items: [fireFixture('f-8')], nextAfter: null });
    await settle();

    expect(root().querySelectorAll('.tf-schedule__row:not(.tf-schedule__row--head)')).toHaveLength(
      2,
    );
    expect(root().querySelector('.tf-schedule__more')).toBeNull();
  });

  it('resumes a paused schedule', async () => {
    const harness = await RouterTestingHarness.create(`/schedules/${ID}`);
    await new Promise((resolve) => setTimeout(resolve));
    backend
      .expectOne(`/api/triggers/${ID}`)
      .flush(triggerFixture({ paused: true, nextFireAt: null, nextFires: [] }));
    backend
      .expectOne((request) => request.url === `/api/triggers/${ID}/fires`)
      .flush({ items: [], nextAfter: null });
    await harness.fixture.whenStable();
    const root = harness.routeNativeElement ?? document.body;
    expect(root.querySelector('.tf-schedule__state--paused')).not.toBeNull();

    root.querySelector<HTMLButtonElement>('.tf-schedule__toggle')?.click();
    backend
      .expectOne({ method: 'POST', url: `/api/triggers/${ID}/resume` })
      .flush(triggerFixture());
    await harness.fixture.whenStable();

    expect(root.querySelector('.tf-schedule__state--paused')).toBeNull();
  });

  it('deletes after confirming and goes back to the list', async () => {
    const { root, settle } = await open();

    root().querySelector<HTMLButtonElement>('.tf-schedule__delete')?.click();
    await settle();
    [...document.querySelectorAll<HTMLButtonElement>('mat-dialog-actions button')].at(-1)?.click();
    await new Promise((resolve) => setTimeout(resolve, 300));
    await settle();
    backend
      .expectOne({ method: 'DELETE', url: `/api/triggers/${ID}` })
      .flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    await settle();

    expect(TestBed.inject(Router).url).toBe('/schedules');
    backend.match('/api/triggers');
  });

  it('shows not found without the snack bar', async () => {
    const harness = await RouterTestingHarness.create(`/schedules/${ID}`);
    await new Promise((resolve) => setTimeout(resolve));
    backend
      .expectOne(`/api/triggers/${ID}`)
      .flush({ title: 'Not Found' }, { status: 404, statusText: 'Not Found' });
    await harness.fixture.whenStable();

    expect(
      (harness.routeNativeElement ?? document.body).querySelector('.tf-schedule__message'),
    ).not.toBeNull();
    expect(notifier.error).not.toHaveBeenCalled();
  });
});
