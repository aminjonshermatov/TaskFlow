import { Component } from '@angular/core';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { APP_CONFIG } from '@core/config/app-config';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { provideIcons } from '@core/icons/icons';
import { Notifier } from '@core/notifications/notifier';
import { RunLayoutEngine } from '@entities/run/data/run-layout-engine';
import {
  TEMPLATE_ID,
  templateFixture,
  templateSummary,
} from '@entities/template/testing/template-fixtures';
import { RUN_TEMPLATE_MESSAGES } from './run-template-dialog';

@Component({ template: '' })
class Stub {}

const settle = async (harness: RouterTestingHarness): Promise<void> => {
  await new Promise((resolve) => setTimeout(resolve));
  await harness.fixture.whenStable();
};

describe('templates pages', () => {
  let backend: HttpTestingController;
  let notifier: { error: ReturnType<typeof vi.fn> };
  const layout = vi.fn();

  beforeEach(() => {
    notifier = { error: vi.fn() };
    layout.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideRouter(
          [
            { path: 'templates', loadChildren: () => import('./templates.routes') },
            { path: 'runs/:id', component: Stub },
            { path: 'schedules/new', component: Stub },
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
        { provide: RunLayoutEngine, useValue: { layout } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    document.querySelectorAll('.cdk-overlay-container').forEach((overlay) => {
      overlay.remove();
    });
  });

  async function openTemplate(url = `/templates/${TEMPLATE_ID}`) {
    const harness = await RouterTestingHarness.create(url);
    backend.expectOne(`/api/templates/${TEMPLATE_ID}`).flush(templateFixture());
    backend.expectOne(`/api/templates/${TEMPLATE_ID}/versions`).flush([
      { version: 2, createdAt: '2026-12-30T11:00:00Z', note: 'second', taskCount: 2 },
      { version: 1, createdAt: '2026-12-30T10:00:00Z', note: null, taskCount: 1 },
    ]);
    backend
      .expectOne(
        (request) =>
          request.url === '/api/runs' && request.params.get('templateId') === TEMPLATE_ID,
      )
      .flush({ items: [], nextAfter: null });
    await settle(harness);
    return { harness, root: (): HTMLElement => harness.routeNativeElement ?? document.body };
  }

  it('lists templates and searches by name', async () => {
    const harness = await RouterTestingHarness.create('/templates');
    await new Promise((resolve) => setTimeout(resolve));
    backend
      .expectOne((request) => request.url === '/api/templates')
      .flush({
        items: [templateSummary('t-1', 'deploy'), templateSummary('t-2', 'nightly')],
        nextAfter: null,
      });
    await settle(harness);
    const root = harness.routeNativeElement ?? document.body;
    expect(
      [...root.querySelectorAll('.tf-templates__name')].map((link) => link.getAttribute('href')),
    ).toEqual(['/templates/t-1', '/templates/t-2']);

    const search = root.querySelector<HTMLInputElement>('.tf-templates__search input');
    if (search !== null) {
      search.value = 'night';
      search.dispatchEvent(new Event('input'));
    }
    await new Promise((resolve) => setTimeout(resolve, 300));
    const query = backend.expectOne((request) => request.url === '/api/templates');
    expect(query.request.params.get('q')).toBe('night');
    query.flush({ items: [], nextAfter: null });
    await settle(harness);
    expect(root.querySelector('.tf-templates__empty')).not.toBeNull();
  });

  it('switches the list to archived templates', async () => {
    const harness = await RouterTestingHarness.create('/templates');
    await new Promise((resolve) => setTimeout(resolve));
    backend
      .expectOne((request) => request.url === '/api/templates')
      .flush({ items: [], nextAfter: null });
    await settle(harness);
    const root = harness.routeNativeElement ?? document.body;

    root.querySelector<HTMLButtonElement>('.tf-templates__chip--archived')?.click();
    await new Promise((resolve) => setTimeout(resolve));
    const archived = backend.expectOne((request) => request.url === '/api/templates');
    expect(archived.request.params.get('archived')).toBe('true');
    archived.flush({ items: [], nextAfter: null });
    await settle(harness);
    expect(root.querySelector('.tf-templates__chip--archived')?.getAttribute('aria-pressed')).toBe(
      'true',
    );
  });

  it('draws the graph by the stored positions without automatic layout', async () => {
    const { root } = await openTemplate();

    expect(layout).not.toHaveBeenCalled();
    expect(root().querySelectorAll('.tf-run-graph__node')).toHaveLength(2);
    expect(root().querySelectorAll('.tf-template__params dt')).toHaveLength(2);
    expect(root().querySelector('.tf-template__edit')).not.toBeNull();
  });

  it('expands the graph to the whole window and back', async () => {
    const { harness, root } = await openTemplate();
    const requestFullscreen = vi.fn(() => Promise.resolve());
    const exitFullscreen = vi.fn(() => Promise.resolve());
    document.documentElement.requestFullscreen = requestFullscreen;
    document.exitFullscreen = exitFullscreen;
    Object.defineProperty(document, 'fullscreenElement', {
      configurable: true,
      get: () => document.documentElement,
    });

    root().querySelector<HTMLButtonElement>('.tf-run-graph__fullscreen')?.click();
    await settle(harness);

    expect(root().querySelector('.tf-template__graph-box--expanded')).not.toBeNull();
    expect(requestFullscreen).toHaveBeenCalled();
    expect(root().querySelector('.tf-run-graph__fullscreen')?.getAttribute('aria-pressed')).toBe(
      'true',
    );

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await settle(harness);
    expect(root().querySelector('.tf-template__graph-box--expanded')).toBeNull();
    expect(exitFullscreen).toHaveBeenCalled();
    Object.defineProperty(document, 'fullscreenElement', { configurable: true, get: () => null });
  });

  it('says which tasks set their own value for a parameter', async () => {
    const harness = await RouterTestingHarness.create(`/templates/${TEMPLATE_ID}`);
    const template = templateFixture();
    backend.expectOne(`/api/templates/${TEMPLATE_ID}`).flush({
      ...template,
      version: {
        ...template.version,
        definition: {
          tasks: template.version.definition.tasks.map((task) =>
            task.key === 'ship' ? { ...task, params: { env: 'staging' } } : task,
          ),
        },
      },
    });
    backend.expectOne(`/api/templates/${TEMPLATE_ID}/versions`).flush([]);
    backend
      .expectOne((request) => request.url === '/api/runs')
      .flush({ items: [], nextAfter: null });
    await settle(harness);
    const root = harness.routeNativeElement ?? document.body;
    expect(root.querySelectorAll('.tf-template__overridden')).toHaveLength(1);

    root.querySelector<HTMLButtonElement>('.tf-template__run')?.click();
    await settle(harness);
    expect(document.querySelectorAll('.tf-run-template__overridden')).toHaveLength(1);
  });

  it('archives a template, keeps it readable and restores it', async () => {
    const { harness, root } = await openTemplate();

    root().querySelector<HTMLButtonElement>('.tf-template__archive')?.click();
    await settle(harness);
    [...document.querySelectorAll<HTMLButtonElement>('mat-dialog-actions button')].at(-1)?.click();
    await new Promise((resolve) => setTimeout(resolve, 300));
    await settle(harness);
    backend
      .expectOne({ method: 'DELETE', url: `/api/templates/${TEMPLATE_ID}` })
      .flush(null, { status: 204, statusText: 'No Content' });
    await settle(harness);
    backend
      .expectOne({ method: 'GET', url: `/api/templates/${TEMPLATE_ID}` })
      .flush(templateFixture({ archivedAt: '2026-12-30T12:00:00Z' }));
    await settle(harness);

    expect(TestBed.inject(Router).url).toBe(`/templates/${TEMPLATE_ID}`);
    expect(root().querySelector('.tf-template__archived')).not.toBeNull();
    expect(root().querySelector('.tf-template__run')).toBeNull();
    expect(root().querySelector('.tf-template__edit')).toBeNull();
    expect(root().querySelector('.tf-template__schedule')).toBeNull();
    expect(root().querySelector('.tf-template__copy')).not.toBeNull();

    root().querySelector<HTMLButtonElement>('.tf-template__restore')?.click();
    backend
      .expectOne({ method: 'POST', url: `/api/templates/${TEMPLATE_ID}/restore` })
      .flush(templateFixture());
    await settle(harness);
    expect(root().querySelector('.tf-template__archived')).toBeNull();
    expect(root().querySelector('.tf-template__run')).not.toBeNull();
  });

  it('shows why a restore failed without the snack bar', async () => {
    const harness = await RouterTestingHarness.create(`/templates/${TEMPLATE_ID}`);
    backend
      .expectOne(`/api/templates/${TEMPLATE_ID}`)
      .flush(templateFixture({ archivedAt: '2026-12-30T12:00:00Z' }));
    backend.expectOne(`/api/templates/${TEMPLATE_ID}/versions`).flush([]);
    backend
      .expectOne((request) => request.url === '/api/runs')
      .flush({ items: [], nextAfter: null });
    await settle(harness);
    const root = harness.routeNativeElement ?? document.body;

    root.querySelector<HTMLButtonElement>('.tf-template__restore')?.click();
    backend
      .expectOne({ method: 'POST', url: `/api/templates/${TEMPLATE_ID}/restore` })
      .flush(
        { title: 'A template with this name exists.', status: 409 },
        { status: 409, statusText: 'Conflict' },
      );
    await settle(harness);

    expect(root.querySelector('.tf-template__problem')).not.toBeNull();
    expect(notifier.error).not.toHaveBeenCalled();
  });

  it('runs a template with parameters after checking the required ones', async () => {
    const { harness, root } = await openTemplate();

    root().querySelector<HTMLButtonElement>('.tf-template__run')?.click();
    await settle(harness);
    const submit = document.querySelector<HTMLButtonElement>('.tf-run-template__submit');
    submit?.click();
    await settle(harness);
    backend.expectNone(`/api/templates/${TEMPLATE_ID}/runs`);
    expect(document.querySelector('.tf-run-template__error')?.textContent).toContain(
      RUN_TEMPLATE_MESSAGES.required,
    );

    const env = document.querySelector<HTMLInputElement>('input[data-param="env"]');
    if (env !== null) {
      env.value = 'prod; echo x';
      env.dispatchEvent(new Event('input'));
    }
    const priority = document.querySelector<HTMLSelectElement>('.tf-run-template__priority select');
    expect(priority?.value).toBe('');
    if (priority !== null) {
      priority.value = 'high';
      priority.dispatchEvent(new Event('change'));
    }
    await settle(harness);
    submit?.click();
    const run = backend.expectOne({ method: 'POST', url: `/api/templates/${TEMPLATE_ID}/runs` });
    expect(run.request.body).toEqual({
      version: 2,
      params: { env: 'prod; echo x' },
      priority: 'high',
    });
    expect(run.request.headers.get('Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/);
    run.flush({ id: 'run-1' }, { status: 201, statusText: 'Created' });
    await new Promise((resolve) => setTimeout(resolve, 300));
    await settle(harness);

    expect(TestBed.inject(Router).url).toBe('/runs/run-1');
    expect(notifier.error).not.toHaveBeenCalled();
  });

  it('switches versions without reloading the template, its versions or runs', async () => {
    const { harness, root } = await openTemplate();
    layout.mockResolvedValue({ width: 10, height: 10, nodes: [], edges: [] });

    const select = root().querySelector<HTMLSelectElement>('.tf-template__version select');
    if (select !== null) {
      select.value = '1';
      select.dispatchEvent(new Event('change'));
    }
    await settle(harness);

    backend
      .expectOne(`/api/templates/${TEMPLATE_ID}/versions/1`)
      .flush({ ...templateFixture().version, version: 1, layout: {} });
    backend.expectNone(`/api/templates/${TEMPLATE_ID}`);
    backend.expectNone(`/api/templates/${TEMPLATE_ID}/versions`);
    backend.expectNone((request) => request.url === '/api/runs');
    await settle(harness);
    expect(root().querySelector('.tf-template__old')).not.toBeNull();
  });

  it('opens an older version for running but not for editing', async () => {
    layout.mockResolvedValue({ width: 10, height: 10, nodes: [], edges: [] });
    const harness = await RouterTestingHarness.create(`/templates/${TEMPLATE_ID}?version=1`);
    backend.expectOne(`/api/templates/${TEMPLATE_ID}`).flush(templateFixture());
    backend.expectOne(`/api/templates/${TEMPLATE_ID}/versions`).flush([]);
    backend
      .expectOne((request) => request.url === '/api/runs')
      .flush({ items: [], nextAfter: null });
    await settle(harness);
    backend.expectOne(`/api/templates/${TEMPLATE_ID}/versions/1`).flush({
      ...templateFixture().version,
      version: 1,
      layout: {},
    });
    layout.mockResolvedValue({ width: 10, height: 10, nodes: [], edges: [] });
    await settle(harness);
    const root = harness.routeNativeElement ?? document.body;

    expect(root.querySelector('.tf-template__old')).not.toBeNull();
    expect(root.querySelector('.tf-template__edit')).toBeNull();
    expect(layout).toHaveBeenCalled();
  });
});
