import { Component } from '@angular/core';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DeferBlockBehavior, TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { APP_CONFIG } from '@core/config/app-config';
import { provideWorkerLimitsStub } from '@entities/job/testing/worker-limits-stub';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { provideIcons } from '@core/icons/icons';
import { Notifier } from '@core/notifications/notifier';
import { triggerFixture } from '@entities/trigger/testing/trigger-fixtures';
import {
  EDITOR_SETTINGS_EVENTS,
  EDITOR_SETTINGS_KEY,
  EDITOR_SETTINGS_STORAGE,
} from '@shared/ui/code-editor/editor-settings';
import { PREVIEW_DEBOUNCE_MS, SCHEDULE_FORM_MESSAGES } from './schedule-form-page';

@Component({ template: '' })
class Stub {}

const TRIGGER_ID = triggerFixture().id;
const validation = (errors: Record<string, string[]>) => ({
  type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
  title: 'One or more validation errors occurred.',
  status: 400,
  errors,
});
const BAD_REQUEST = { status: 400, statusText: 'Bad Request' };

describe('ScheduleFormPage', () => {
  let backend: HttpTestingController;
  let notifier: { error: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    notifier = { error: vi.fn() };
    const settings = new Map([[EDITOR_SETTINGS_KEY, '{"template":""}']]);
    TestBed.configureTestingModule({
      deferBlockBehavior: DeferBlockBehavior.Manual,
      providers: [
        provideRouter(
          [
            { path: 'schedules', loadChildren: () => import('./schedules.routes') },
            { path: 'done/:id', component: Stub },
          ],
          withComponentInputBinding(),
        ),
        provideTaskFlowHttp(),
        provideHttpClientTesting(),
        provideWorkerLimitsStub(),
        provideIcons(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 60_000 },
        },
        { provide: Notifier, useValue: notifier },
        {
          provide: EDITOR_SETTINGS_STORAGE,
          useValue: { getItem: (key: string) => settings.get(key) ?? null, setItem: vi.fn() },
        },
        { provide: EDITOR_SETTINGS_EVENTS, useValue: null },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    backend.verify();
  });

  async function open(url: string) {
    const harness = await RouterTestingHarness.create(url);
    const root = (): HTMLElement => harness.routeNativeElement ?? document.body;
    const settle = (): Promise<void> => harness.fixture.whenStable();
    const query = (selector: string): HTMLElement => {
      const found = root().querySelector<HTMLElement>(selector);
      if (found === null) {
        throw new Error(`${selector} not found`);
      }
      return found;
    };
    const type = async (selector: string, value: string): Promise<void> => {
      const input = query(selector) as HTMLInputElement | HTMLTextAreaElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
      await settle();
    };
    const debounce = async (): Promise<void> => {
      await new Promise((resolve) => setTimeout(resolve, PREVIEW_DEBOUNCE_MS + 50));
      await settle();
    };
    const previewRequest = () =>
      backend.expectOne({ method: 'POST', url: '/api/triggers/preview' });
    return { harness, root, settle, query, type, debounce, previewRequest };
  }

  const cronInput = '.tf-schedule-form__field--cron input';

  it('shows the next fires the server computes for the typed expression', async () => {
    const { debounce, previewRequest, root } = await open('/schedules/new');
    await debounce();

    const preview = previewRequest();
    const sent = preview.request.body as { cron: string; timeZone: string };
    expect(sent.cron).toBe('0 9 * * 1-5');
    expect(sent.timeZone).not.toBe('');
    preview.flush({ nextFires: ['2026-12-30T06:00:00Z', '2026-12-31T06:00:00Z'] });
    await debounce();

    expect(root().querySelectorAll('.tf-schedule-form__fires li')).toHaveLength(2);
  });

  it('highlights an invalid expression before the form is sent', async () => {
    const { debounce, previewRequest, type, query, root } = await open('/schedules/new');
    await debounce();
    previewRequest().flush({ nextFires: [] });

    await type(cronInput, '0 9 * *');
    await debounce();
    previewRequest().flush(validation({ Cron: ['Exactly 5 fields.'] }), BAD_REQUEST);
    await debounce();

    expect(query(cronInput).classList).toContain('tf-schedule-form__input--invalid');
    expect(query(cronInput).getAttribute('aria-invalid')).toBe('true');
    expect(root().querySelector('.tf-schedule-form__error--cron')).not.toBeNull();
    expect(root().querySelector('.tf-schedule-form__error--zone')).toBeNull();
    expect(notifier.error).not.toHaveBeenCalled();
  });

  it('creates a job schedule without a start time and opens it', async () => {
    const { debounce, previewRequest, type, query, settle } = await open('/schedules/new');
    await debounce();
    previewRequest().flush({ nextFires: [] });
    await type('.tf-schedule-form__schedule input[type="text"]', 'nightly');
    query('.tf-schedule-form__save').click();
    await settle();
    backend.expectNone('/api/triggers');
    expect(query('[id$="-command-errors"]').textContent.trim()).not.toBe('');
    await type('.tf-code-editor__fallback', 'make');

    query('.tf-schedule-form__save').click();
    await settle();
    const create = backend.expectOne({ method: 'POST', url: '/api/triggers' });
    const body = create.request.body as Record<string, unknown>;
    expect(body).toMatchObject({ name: 'nightly', cron: '0 9 * * 1-5', overlap: 'skip' });
    expect(body['job']).toMatchObject({ command: 'make', startAt: null });
    expect(body['run']).toBeUndefined();
    expect(query('.tf-schedule-form').querySelector('input[type="radio"][value="at"]')).toBeNull();
    expect(query('.tf-schedule-form__save').hasAttribute('disabled')).toBe(true);
    create.flush(triggerFixture({ id: 'new-id' }), { status: 201, statusText: 'Created' });
    await settle();
    await settle();

    expect(TestBed.inject(Router).url).toBe('/schedules/new-id');
    backend.match('/api/triggers/new-id');
    backend.match(() => true);
  });

  it('shows server errors at the schedule fields and the job fields', async () => {
    const { debounce, previewRequest, query, root, settle, type } = await open('/schedules/new');
    await debounce();
    previewRequest().flush({ nextFires: [] });
    await type('.tf-code-editor__fallback', 'make');

    query('.tf-schedule-form__save').click();
    await settle();
    backend
      .expectOne({ method: 'POST', url: '/api/triggers' })
      .flush(
        validation({ TimeZone: ['Unknown time zone.'], 'Job.TimeoutSeconds': ['Too long.'] }),
        BAD_REQUEST,
      );
    await new Promise((resolve) => setTimeout(resolve));
    await settle();

    expect(root().querySelector('.tf-schedule-form__failure')?.textContent).toContain(
      SCHEDULE_FORM_MESSAGES.server,
    );
    expect(
      root().querySelectorAll('#tf-schedule-form-cron-errors .tf-schedule-form__error'),
    ).toHaveLength(1);
    expect(root().querySelector('[id$="-timeoutSeconds-errors"]')?.textContent.trim()).not.toBe('');
    expect(notifier.error).not.toHaveBeenCalled();

    await type(
      '.tf-schedule-form__pair .tf-schedule-form__field:not(.tf-schedule-form__field--cron) input',
      'Pacific/Chatham',
    );
    expect(
      root().querySelectorAll('#tf-schedule-form-cron-errors .tf-schedule-form__error'),
    ).toHaveLength(0);
    await debounce();
    previewRequest().flush({ nextFires: [] });
  });

  it('offers no run JSON for a new schedule', async () => {
    const { debounce, previewRequest, root } = await open('/schedules/new');
    await debounce();
    previewRequest().flush({ nextFires: [] });

    expect(root().querySelector('input[name="kind"][value="run"]')).toBeNull();
    expect(root().querySelector('input[name="kind"][value="template"]')).not.toBeNull();
  });

  it('keeps run JSON for a stored run trigger and refuses JSON that is not an object', async () => {
    const { debounce, previewRequest, query, type, root, settle } = await open(
      `/schedules/${TRIGGER_ID}/edit`,
    );
    backend.expectOne(`/api/triggers/${TRIGGER_ID}`).flush(
      triggerFixture({
        kind: 'run',
        job: null,
        run: { name: 'nightly', tasks: [{ key: 'a', command: 'true', timeoutSeconds: 5 }] },
      }),
    );
    await settle();
    await debounce();
    previewRequest().flush({ nextFires: [] });
    expect((query('input[name="kind"][value="run"]') as HTMLInputElement).checked).toBe(true);

    await type('.tf-schedule-form__json', '[1, 2]');
    query('.tf-schedule-form__save').click();
    await settle();
    backend.expectNone(`/api/triggers/${TRIGGER_ID}`);
    expect(root().querySelector('.tf-schedule-form__error--run')?.textContent).toContain(
      SCHEDULE_FORM_MESSAGES.runJson,
    );

    await type(
      '.tf-schedule-form__json',
      '{"tasks":[{"key":"b","command":"true","timeoutSeconds":5}]}',
    );
    query('.tf-schedule-form__save').click();
    await settle();
    const replace = backend.expectOne({ method: 'PUT', url: `/api/triggers/${TRIGGER_ID}` });
    expect(replace.request.body).toMatchObject({
      run: { tasks: [{ key: 'b', command: 'true', timeoutSeconds: 5 }] },
    });
    expect((replace.request.body as Record<string, unknown>)['job']).toBeUndefined();
    replace.flush(validation({}), BAD_REQUEST);
  });

  it('schedules a template picked from the list with its parameters', async () => {
    const { debounce, previewRequest, query, settle, root } = await open(
      '/schedules/new?template=tpl-1',
    );
    const template = {
      id: 'tpl-1',
      name: 'deploy',
      description: null,
      latestVersion: 2,
      createdAt: '2026-12-30T10:00:00Z',
      updatedAt: '2026-12-30T10:00:00Z',
      version: {
        version: 2,
        createdAt: '2026-12-30T10:00:00Z',
        note: null,
        params: [{ name: 'env', required: true }],
        layout: {},
        definition: { tasks: [{ key: 'a', command: 'true', timeoutSeconds: 10 }] },
      },
    };
    backend
      .expectOne('/api/templates/tpl-1/versions')
      .flush([{ version: 2, createdAt: '2026-12-30T10:00:00Z', note: null, taskCount: 2 }]);
    for (const request of backend.match('/api/templates/tpl-1')) {
      request.flush(template);
    }
    await debounce();
    const search = backend.expectOne((request) => request.url === '/api/templates');
    expect(search.request.params.get('q')).toBeNull();
    search.flush({ items: [], nextAfter: null });
    await settle();
    expect(
      [...root().querySelectorAll<HTMLOptionElement>('.tf-schedule-template__template option')].map(
        (option) => option.value,
      ),
    ).toEqual(['', 'tpl-1']);
    await debounce();
    previewRequest().flush({ nextFires: [] });
    expect((query('input[name="kind"][value="template"]') as HTMLInputElement).checked).toBe(true);
    const env = root().querySelector<HTMLInputElement>('input[data-param="env"]');
    if (env !== null) {
      env.value = 'prod';
      env.dispatchEvent(new Event('input'));
    }
    const priority = root().querySelector<HTMLSelectElement>(
      '.tf-schedule-template__priority select',
    );
    if (priority !== null) {
      priority.value = 'low';
      priority.dispatchEvent(new Event('change'));
    }
    await settle();

    query('.tf-schedule-form__save').click();
    await settle();
    const create = backend.expectOne({ method: 'POST', url: '/api/triggers' });
    expect(create.request.body).toMatchObject({
      template: { templateId: 'tpl-1', version: null, params: { env: 'prod' }, priority: 'low' },
    });
    expect((create.request.body as Record<string, unknown>)['job']).toBeUndefined();
    create.flush(
      validation({ 'Template.Params.region': ['Parameter region is required.'] }),
      BAD_REQUEST,
    );
    await new Promise((resolve) => setTimeout(resolve));
    await settle();

    expect(root().querySelector('.tf-schedule-template__error')?.textContent).toContain(
      'Params.region',
    );
  });

  it('fills the form from the stored trigger and replaces it', async () => {
    const { debounce, previewRequest, query, settle, harness } = await open(
      `/schedules/${TRIGGER_ID}/edit`,
    );
    backend
      .expectOne(`/api/triggers/${TRIGGER_ID}`)
      .flush(triggerFixture({ cron: '*/5 * * * *', timeZone: 'Europe/Moscow', overlap: 'allow' }));
    await settle();
    await debounce();
    expect(previewRequest().request.body).toEqual({
      cron: '*/5 * * * *',
      timeZone: 'Europe/Moscow',
    });
    expect((query(cronInput) as HTMLInputElement).value).toBe('*/5 * * * *');
    expect((query('input[name="overlap"][value="allow"]') as HTMLInputElement).checked).toBe(true);

    query('.tf-schedule-form__save').click();
    await settle();
    const replace = backend.expectOne({ method: 'PUT', url: `/api/triggers/${TRIGGER_ID}` });
    expect(replace.request.body).toMatchObject({
      cron: '*/5 * * * *',
      job: { command: 'make', timeoutSeconds: 60 },
    });
    replace.flush(validation({}), BAD_REQUEST);
    await harness.fixture.whenStable();
  });
});
