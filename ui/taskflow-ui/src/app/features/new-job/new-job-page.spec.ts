import { ApplicationRef, Component, type WritableSignal, signal } from '@angular/core';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DeferBlockBehavior, TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { CONFIRM } from '@core/browser/confirm';
import { APP_CONFIG } from '@core/config/app-config';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { provideIcons } from '@core/icons/icons';
import { Notifier } from '@core/notifications/notifier';
import { Clock } from '@core/time/clock';
import { JobsStore } from '@entities/job/data/jobs.store';
import { LIMIT_DEFAULT_TEXT, serverFieldMessage } from '@entities/job/model/job-spec';
import { FORMAT_NUMBER } from '@shared/format/number';
import {
  DEFAULT_COMMAND_TEMPLATE,
  EDITOR_SETTINGS_EVENTS,
  EDITOR_SETTINGS_KEY,
  EDITOR_SETTINGS_STORAGE,
  EditorSettings,
} from '@shared/ui/code-editor/editor-settings';
import { provideWorkerLimitsStub } from '@entities/job/testing/worker-limits-stub';
import type { WorkerLimits } from '@entities/job/model/worker-limits';
import { jobFixture } from '@entities/job/testing/job-fixtures';
import type NewJobPage from './new-job-page';
import {
  INPUTS_NOT_READY_MESSAGE,
  INPUTS_NOT_READY_TITLE,
  KEY_REUSED_MESSAGE,
} from './new-job-page';
import { PICKER_DEBOUNCE_MS } from '@entities/resource/ui/resource-picker';
import { resource } from '@entities/resource/testing/resource-fixtures';
import { Subject, firstValueFrom } from 'rxjs';
import { ResourceUploader, type UploadProgress } from '@entities/resource/data/resource-uploader';

@Component({ template: '' })
class JobCardStub {}

let current: () => HTMLElement = () => document.body;
const pageElement = (): HTMLElement => current();
const failure = (): Element | null => pageElement().querySelector('.tf-new-job__failure');
const numberInputs = (): number => pageElement().querySelectorAll('input[type="number"]').length;

const JOB_ID = '0194f3a2-0000-7000-8000-0000000000aa';

describe('NewJobPage', () => {
  let backend: HttpTestingController;
  let limits: WritableSignal<WorkerLimits | null>;
  let confirm: ReturnType<typeof vi.fn<(message: string) => boolean>>;
  let notifier: { error: ReturnType<typeof vi.fn> };
  let settingsStorage: Map<string, string>;
  let uploading: Subject<UploadProgress>;
  let upload: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    confirm = vi.fn<(message: string) => boolean>(() => false);
    notifier = { error: vi.fn() };
    settingsStorage = new Map([[EDITOR_SETTINGS_KEY, '{"template":""}']]);
    uploading = new Subject();
    limits = signal(null);
    upload = vi.fn(() => uploading);
    TestBed.configureTestingModule({
      deferBlockBehavior: DeferBlockBehavior.Manual,
      providers: [
        provideRouter(
          [
            { path: 'jobs/new', loadChildren: () => import('./new-job.routes') },
            { path: 'jobs/:id', component: JobCardStub },
            { path: 'jobs', component: JobCardStub },
          ],
          withComponentInputBinding(),
        ),
        provideTaskFlowHttp(),
        provideHttpClientTesting(),
        provideWorkerLimitsStub(limits),
        provideIcons(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 5_000 },
        },
        { provide: CONFIRM, useValue: confirm },
        { provide: Notifier, useValue: notifier },
        {
          provide: EDITOR_SETTINGS_STORAGE,
          useValue: {
            getItem: (key: string) => settingsStorage.get(key) ?? null,
            setItem: (key: string, value: string) => settingsStorage.set(key, value),
          },
        },
        { provide: EDITOR_SETTINGS_EVENTS, useValue: null },
        { provide: ResourceUploader, useValue: { upload } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    document.querySelectorAll('.cdk-overlay-container').forEach((overlay) => {
      overlay.remove();
    });
    backend.verify();
    vi.restoreAllMocks();
  });

  async function open(url = '/jobs/new') {
    const harness = await RouterTestingHarness.create(url);
    const element = (): HTMLElement => {
      const native = harness.routeNativeElement;
      if (native === null) {
        throw new Error('NewJobPage did not render');
      }
      return native;
    };
    const page = (): NewJobPage => harness.routeDebugElement?.componentInstance as NewJobPage;
    const settle = (): Promise<void> => harness.fixture.whenStable();
    const query = (selector: string): HTMLElement => {
      const found = element().querySelector<HTMLElement>(selector);
      if (found === null) {
        throw new Error(`${selector} not found`);
      }
      return found;
    };
    const typeCommand = async (command: string): Promise<void> => {
      const editor = query('.tf-code-editor__fallback') as HTMLTextAreaElement;
      editor.value = command;
      editor.dispatchEvent(new Event('input'));
      await settle();
    };
    const setNumber = async (index: number, value: string): Promise<void> => {
      const input = element().querySelectorAll<HTMLInputElement>('input[type="number"]')[index];
      if (input === undefined) {
        throw new Error(`number input ${String(index)} not found`);
      }
      input.value = value;
      input.dispatchEvent(new Event('input'));
      await settle();
    };
    const clickCreate = (): void => {
      query('button[type="submit"]').click();
      TestBed.tick();
    };
    current = element;
    return { harness, page, settle, query, typeCommand, setNumber, clickCreate };
  }

  const submitRequest = () => backend.expectOne({ method: 'POST', url: '/api/jobs' });

  it('creates a job with an idempotency key and opens its card', async () => {
    const { typeCommand, clickCreate, settle } = await open();
    await typeCommand('echo hi');

    clickCreate();
    const request = submitRequest();
    expect(request.request.headers.get('Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/);
    expect(request.request.body).toEqual({
      command: 'echo hi',
      startAt: null,
      timeoutSeconds: 60,
      priority: 'normal',
      retry: { maxAttempts: 1, retryOn: [], backoffSeconds: 0 },
    });
    request.flush(jobFixture({ id: JOB_ID, command: 'echo hi' }), {
      status: 201,
      statusText: 'Created',
    });
    await settle();

    expect(TestBed.inject(Router).url).toBe(`/jobs/${JOB_ID}`);
    expect(TestBed.inject(JobsStore).byId(JOB_ID)?.command).toBe('echo hi');
    expect(confirm).not.toHaveBeenCalled();
  });

  it('sends job params from the form', async () => {
    const { typeCommand, clickCreate, settle, query } = await open();
    await typeCommand('echo "$TASKFLOW_PARAM_env"');
    query('.tf-job-params-fields__add').click();
    await settle();
    const [name, value] = [
      query('.tf-job-params-fields__name') as HTMLInputElement,
      query('.tf-job-params-fields__value') as HTMLInputElement,
    ];
    name.value = 'env';
    name.dispatchEvent(new Event('input'));
    value.value = 'prod';
    value.dispatchEvent(new Event('input'));
    await settle();

    clickCreate();
    const request = submitRequest();
    expect(request.request.body).toMatchObject({ params: { env: 'prod' } });
    request.flush(jobFixture({ id: JOB_ID }), { status: 201, statusText: 'Created' });
    await settle();
  });

  it('does not send an invalid form and shows why', async () => {
    const { clickCreate, query } = await open();

    clickCreate();

    backend.expectNone('/api/jobs');
    expect(query('[id$="-command-errors"]').textContent.trim()).not.toBe('');
  });

  it('sends once on a double click', async () => {
    const { typeCommand, query, settle } = await open();
    await typeCommand('echo hi');

    const button = query('button[type="submit"]') as HTMLButtonElement;
    button.click();
    button.click();
    TestBed.tick();

    expect(button.disabled).toBe(true);
    submitRequest().flush(jobFixture({ id: JOB_ID }));
    await settle();
  });

  it('submits with Ctrl+Enter from the command editor', async () => {
    const { typeCommand, query, settle } = await open();
    await typeCommand('echo hi');

    query('.tf-code-editor__fallback').dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Enter', ctrlKey: true }),
    );

    submitRequest().flush(jobFixture({ id: JOB_ID }));
    await settle();
  });

  it('retries with the same key after a network error and treats 200 like 201', async () => {
    const { typeCommand, clickCreate, settle } = await open();
    await typeCommand('echo hi');

    clickCreate();
    const first = submitRequest();
    const key = first.request.headers.get('Idempotency-Key');
    first.error(new ProgressEvent('error'));
    await settle();
    expect(failure()).not.toBeNull();
    expect(notifier.error).not.toHaveBeenCalled();

    clickCreate();
    const second = submitRequest();
    expect(second.request.headers.get('Idempotency-Key')).toBe(key);
    second.flush(jobFixture({ id: JOB_ID }), { status: 200, statusText: 'OK' });
    await settle();

    expect(TestBed.inject(Router).url).toBe(`/jobs/${JOB_ID}`);
  });

  it('uses a new key when the form changes after a failure', async () => {
    const { typeCommand, clickCreate } = await open();
    await typeCommand('echo hi');

    clickCreate();
    const first = submitRequest();
    const key = first.request.headers.get('Idempotency-Key');
    first.flush(null, { status: 503, statusText: 'Service Unavailable' });

    await typeCommand('echo bye');
    clickCreate();
    const second = submitRequest();
    expect(second.request.headers.get('Idempotency-Key')).not.toBe(key);
    second.flush(jobFixture({ id: JOB_ID }));
  });

  it('shows server validation errors on the fields', async () => {
    const { typeCommand, clickCreate, settle } = await open();
    await typeCommand('echo hi');

    clickCreate();
    submitRequest().flush(
      {
        title: 'One or more validation errors occurred.',
        status: 400,
        errors: {
          Command: ['Command is not allowed.'],
          TimeoutSeconds: ['Timeout must be between 1 and 86400.'],
        },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    await settle();

    const shown = (field: string) => {
      const errors = pageElement().querySelector(`[id$="-${field}-errors"]`);
      return {
        message: errors?.querySelector('.tf-error-text__message')?.textContent.trim(),
        detail: errors?.querySelector('.tf-error-text__detail'),
      };
    };
    expect(shown('command').message).toBe(
      serverFieldMessage('command', TestBed.inject(FORMAT_NUMBER)),
    );
    expect(shown('command').detail?.textContent.trim()).toBe('Command is not allowed.');
    expect(shown('command').detail?.getAttribute('lang')).toBe('en');
    expect(shown('timeoutSeconds').message).toBe(
      serverFieldMessage('timeoutSeconds', TestBed.inject(FORMAT_NUMBER)),
    );
    expect(shown('timeoutSeconds').detail?.textContent.trim()).toBe(
      'Timeout must be between 1 and 86400.',
    );
  });

  it('explains a reused key and sends the next attempt with a new one', async () => {
    const { typeCommand, clickCreate, settle } = await open();
    await typeCommand('echo hi');

    clickCreate();
    const first = submitRequest();
    const key = first.request.headers.get('Idempotency-Key');
    first.flush(
      {
        title: 'Idempotency-Key was already used for a different request.',
        detail: 'Retry with the original request body, or use a new Idempotency-Key.',
        status: 422,
      },
      { status: 422, statusText: 'Unprocessable Entity' },
    );
    await settle();
    expect(failure()?.querySelector('.tf-error-text__message')?.textContent.trim()).toBe(
      KEY_REUSED_MESSAGE,
    );
    expect(failure()?.querySelector('.tf-error-text__detail')?.textContent.trim()).toBe(
      'Retry with the original request body, or use a new Idempotency-Key.',
    );

    clickCreate();
    const second = submitRequest();
    expect(second.request.headers.get('Idempotency-Key')).not.toBe(key);
    second.flush(jobFixture({ id: JOB_ID }));
  });

  it('adds a ready resource as an input and declares an output, then sends both', async () => {
    const { typeCommand, clickCreate, settle, query } = await open();
    await typeCommand('cat inputs/data.csv > out/result');

    const picker = query('.tf-resource-picker__field') as HTMLInputElement;
    picker.dispatchEvent(new Event('focus'));
    picker.value = 'data';
    picker.dispatchEvent(new Event('input'));
    await new Promise((resolve) => setTimeout(resolve, PICKER_DEBOUNCE_MS + 20));
    backend
      .expectOne(
        (request) =>
          request.url === '/api/resources' &&
          request.params.get('status') === 'ready' &&
          request.params.get('q') === 'data',
      )
      .flush({ items: [resource('r1', { name: 'data.csv' })], nextAfter: null });
    await settle();
    query('.tf-resource-picker__option').dispatchEvent(new MouseEvent('mousedown'));
    picker.dispatchEvent(new Event('blur'));
    await settle();
    await new Promise((resolve) => setTimeout(resolve, PICKER_DEBOUNCE_MS + 20));
    backend
      .expectOne('/api/resources/r1')
      .flush(resource('r1', { name: 'data.csv', files: ['data.csv'] }));
    await settle();
    backend.expectNone((request) => request.url === '/api/resources');
    expect(pageElement().querySelectorAll('.tf-job-resources-fields__row--input')).toHaveLength(1);

    query('.tf-job-resources-fields__add-output').click();
    await settle();
    const name = query('.tf-job-resources-fields__output-name') as HTMLInputElement;
    name.value = 'result';
    name.dispatchEvent(new Event('input'));
    const path = query(
      '.tf-job-resources-fields__row--output .tf-job-resources-fields__path',
    ) as HTMLInputElement;
    path.value = 'out/result';
    path.dispatchEvent(new Event('input'));
    await settle();

    clickCreate();
    const request = submitRequest();
    expect(request.request.body).toMatchObject({
      inputs: [{ resourceId: 'r1' }],
      outputs: [{ name: 'result', path: 'out/result' }],
    });
    request.flush(jobFixture({ id: JOB_ID }), { status: 201, statusText: 'Created' });
    await settle();
  });

  it('uploads a new input from the form and sends the job only once it is ready', async () => {
    const { typeCommand, clickCreate, settle, query } = await open();
    await typeCommand('cat inputs/data.csv');

    query('.tf-job-resources-fields__upload').click();
    await settle();
    const dialog = (): HTMLElement => {
      const found = document.querySelector<HTMLElement>('tf-add-resource-dialog');
      if (found === null) {
        throw new Error('dialog not open');
      }
      return found;
    };
    const picker = dialog().querySelector<HTMLInputElement>('input[type="file"]');
    const file = new File(['1,2'], 'data.csv');
    if (picker !== null) {
      Object.defineProperty(picker, 'files', { value: [file], configurable: true });
      picker.dispatchEvent(new Event('change'));
    }
    await settle();
    dialog().querySelector<HTMLButtonElement>('.tf-add-resource__submit')?.click();
    await new Promise((resolve) => setTimeout(resolve, 300));
    await settle();

    expect(upload).toHaveBeenCalledWith(
      { name: 'data.csv', files: [{ path: 'data.csv', file }] },
      7,
    );
    expect(pageElement().querySelectorAll('.tf-job-resources-fields__row--input')).toHaveLength(1);
    uploading.next({ phase: 'uploading', loaded: 1, total: 2 });
    await settle();
    expect(pageElement().querySelector('.tf-job-resources-fields__progress')).not.toBeNull();

    clickCreate();
    await settle();
    backend.expectNone({ method: 'POST', url: '/api/jobs' });

    uploading.next({ phase: 'done', resource: resource('r-new', { name: 'data.csv' }) });
    uploading.complete();
    await settle();
    expect(pageElement().querySelector('.tf-job-resources-fields__progress')).toBeNull();

    clickCreate();
    const request = submitRequest();
    expect(request.request.body).toMatchObject({ inputs: [{ resourceId: 'r-new' }] });
    request.flush(jobFixture({ id: JOB_ID }), { status: 201, statusText: 'Created' });
    await settle();
  });

  it('explains an input that cannot be used and keeps the key for the next attempt', async () => {
    const { typeCommand, clickCreate, settle } = await open();
    await typeCommand('echo hi');

    clickCreate();
    const first = submitRequest();
    const key = first.request.headers.get('Idempotency-Key');
    first.flush(
      { title: INPUTS_NOT_READY_TITLE, detail: "Resource r1 is 'pending'.", status: 422 },
      { status: 422, statusText: 'Unprocessable Entity' },
    );
    await settle();
    expect(failure()?.querySelector('.tf-error-text__message')?.textContent.trim()).toBe(
      INPUTS_NOT_READY_MESSAGE,
    );
    expect(notifier.error).not.toHaveBeenCalled();

    clickCreate();
    const second = submitRequest();
    expect(second.request.headers.get('Idempotency-Key')).toBe(key);
    second.flush(jobFixture({ id: JOB_ID }));
  });

  it('shows retry settings only for at-least-once and sends them', async () => {
    const { typeCommand, query, settle, setNumber, clickCreate } = await open();
    await typeCommand('echo hi');
    expect(numberInputs()).toBe(3);

    query('input[value="at-least-once"]').click();
    await settle();
    expect(numberInputs()).toBe(5);
    await setNumber(3, '5');

    clickCreate();
    expect(submitRequest().request.body).toMatchObject({
      retry: { maxAttempts: 5, retryOn: ['lost'], backoffSeconds: 10 },
    });
  });

  it('shows the limits of the workers and warns above their ceiling without blocking', async () => {
    const { setNumber, settle, typeCommand, clickCreate } = await open();
    const placeholders = (): (string | undefined)[] =>
      Array.from(
        pageElement().querySelectorAll<HTMLInputElement>('input[type="number"]'),
        (input) => input.placeholder,
      ).slice(1, 3);
    const notes = (): number => pageElement().querySelectorAll('tf-job-limit-note').length;
    const warning = (kind: string): Element | null =>
      pageElement().querySelector(`.tf-job-limit-note__warning--${kind}`);
    expect(placeholders()).toEqual([LIMIT_DEFAULT_TEXT, LIMIT_DEFAULT_TEXT]);
    expect(notes()).toBe(0);

    limits.set({
      memoryMiB: { byDefault: { min: 512, max: 512 }, ceiling: { min: 600, max: 800 } },
      cpuCores: { byDefault: { min: 1, max: 2 }, ceiling: { min: 4, max: 4 } },
    });
    await settle();
    expect(placeholders()).toEqual(['512', '1–2']);
    expect(notes()).toBe(2);
    expect(warning('some') ?? warning('all')).toBeNull();

    await typeCommand('make');
    await setNumber(1, '700');
    expect(warning('some')).not.toBeNull();
    await setNumber(1, '900');
    expect(warning('some')).toBeNull();
    expect(warning('all')).not.toBeNull();

    clickCreate();
    expect(submitRequest().request.body).toMatchObject({ memoryMiB: 900 });
  });

  it('sends the limits typed in the form and leaves out a cleared one', async () => {
    const { typeCommand, setNumber, clickCreate } = await open();
    await typeCommand('make');
    await setNumber(1, '2048');
    await setNumber(1, '');
    await setNumber(2, '1.5');

    clickCreate();

    const body = submitRequest().request.body as Record<string, unknown>;
    expect(body['cpuMillis']).toBe(1500);
    expect('memoryMiB' in body).toBe(false);
  });

  it('hides a stale failure as soon as the form changes', async () => {
    const { typeCommand, clickCreate, settle } = await open();
    await typeCommand('echo hi');
    clickCreate();
    submitRequest().flush(null, { status: 503, statusText: 'Service Unavailable' });
    await settle();
    expect(failure()).not.toBeNull();

    await typeCommand('echo bye');

    expect(failure()).toBeNull();
  });

  it('links each error to its field and announces one summary', async () => {
    const { query, setNumber, clickCreate } = await open();
    await setNumber(0, '0');

    clickCreate();

    const timeout = query('input[type="number"]');
    const describedBy = timeout.getAttribute('aria-describedby') ?? '';
    expect(query(`#${describedBy}`).textContent.trim()).not.toBe('');
    expect(query('.tf-code-editor__fallback').getAttribute('aria-describedby')).toMatch(
      /-command-errors$/,
    );
    expect(query('[aria-live="polite"]').textContent).toMatch(/\b2\b/);
    expect(document.querySelectorAll('tf-field-errors[role="alert"]')).toHaveLength(0);
  });

  it('sends a local start time from the date field as UTC', async () => {
    const { typeCommand, query, settle, clickCreate } = await open();
    await typeCommand('date');

    query('input[value="at"]').click();
    await settle();
    const startAt = query('input[type="datetime-local"]') as HTMLInputElement;
    startAt.value = '2030-05-01T09:30:15';
    startAt.dispatchEvent(new Event('input'));
    await settle();
    expect(pageElement().querySelector('.tf-job-spec-summary__at')).not.toBeNull();

    clickCreate();
    expect(submitRequest().request.body).toMatchObject({
      startAt: new Date(2030, 4, 1, 9, 30, 15).toISOString(),
    });
  });

  it('says the start time is not set instead of starting now', async () => {
    const { query, settle } = await open();
    const summary = (part: string): Element | null =>
      pageElement().querySelector(`.tf-job-spec-summary__${part}`);
    expect(summary('now')).not.toBeNull();

    query('input[value="at"]').click();
    await settle();

    expect(summary('unset')).not.toBeNull();
    expect(summary('now')).toBeNull();
  });

  it('keeps the app unstable until the job is sent and the card opens', async () => {
    const { typeCommand, clickCreate, settle } = await open();
    await typeCommand('echo hi');

    clickCreate();
    const isStable = (): Promise<boolean> =>
      firstValueFrom(TestBed.inject(ApplicationRef).isStable);
    expect(await isStable()).toBe(false);

    submitRequest().flush(jobFixture({ id: JOB_ID }));
    await settle();
    expect(await isStable()).toBe(true);
    expect(TestBed.inject(Router).url).toBe(`/jobs/${JOB_ID}`);
  });

  it('asks before leaving a filled form, but not an untouched one', async () => {
    const { harness, typeCommand } = await open();

    await harness.navigateByUrl('/jobs');
    expect(confirm).not.toHaveBeenCalled();

    await harness.navigateByUrl('/jobs/new');
    await typeCommand('echo hi');
    await harness.navigateByUrl('/jobs');

    expect(confirm).toHaveBeenCalledOnce();
    expect(TestBed.inject(Router).url).toBe('/jobs/new');
  });

  describe('command template', () => {
    const commandValue = (): string | undefined =>
      pageElement().querySelector<HTMLTextAreaElement>('.tf-code-editor__fallback')?.value;

    it('starts a new job from the default template and does not ask before leaving it untouched', async () => {
      settingsStorage.clear();
      const { harness } = await open();

      expect(commandValue()).toBe(DEFAULT_COMMAND_TEMPLATE);
      await harness.navigateByUrl('/jobs');
      expect(confirm).not.toHaveBeenCalled();
    });

    it('uses the stored template', async () => {
      settingsStorage.set(EDITOR_SETTINGS_KEY, '{"template":"set -x\\n"}');
      await open();

      expect(commandValue()).toBe('set -x\n');
    });

    it('keeps the typed command when the template changes in the settings', async () => {
      settingsStorage.clear();
      const { typeCommand, settle } = await open();
      await typeCommand('echo typed');

      TestBed.inject(EditorSettings).update({ template: 'changed\n' });
      await settle();

      expect(commandValue()).toBe('echo typed');
    });

    it('does not add the template to a clone', async () => {
      settingsStorage.clear();
      const { settle } = await open('/jobs/new?from=0194f3a2-0000-7000-8000-0000000000c2');
      backend
        .expectOne('/api/jobs/0194f3a2-0000-7000-8000-0000000000c2')
        .flush({ ...jobFixture({ command: 'echo cloned' }), attempts: [] });
      await settle();

      expect(commandValue()).toBe('echo cloned');
    });
  });

  describe('cloning', () => {
    const SOURCE_ID = '0194f3a2-0000-7000-8000-0000000000c1';
    const source = (overrides: Parameters<typeof jobFixture>[0] = {}) =>
      jobFixture({
        id: SOURCE_ID,
        command: 'echo again',
        timeoutSeconds: 120,
        retry: { maxAttempts: 4, retryOn: ['failed', 'lost'], backoffSeconds: 30 },
        startAt: '2001-01-01T00:00:00Z',
        ...overrides,
      });
    const commandValue = (): string | undefined =>
      pageElement().querySelector<HTMLTextAreaElement>('.tf-code-editor__fallback')?.value;
    const cloneNote = (modifier: string): Element | null =>
      pageElement().querySelector(`.tf-new-job__clone--${modifier}`);
    const openClone = async (job: ReturnType<typeof source>) => {
      const opened = await open(`/jobs/new?from=${SOURCE_ID}`);
      backend.expectOne(`/api/jobs/${SOURCE_ID}`).flush({ ...job, attempts: [] });
      await opened.settle();
      return opened;
    };

    it('fills the form from the job and creates a new one as is', async () => {
      const { clickCreate, settle } = await openClone(source());

      expect(cloneNote('ready')?.querySelector('a')?.getAttribute('href')).toBe(
        `/jobs/${SOURCE_ID}`,
      );
      clickCreate();
      const request = submitRequest();
      expect(request.request.body).toEqual({
        command: 'echo again',
        startAt: null,
        timeoutSeconds: 120,
        priority: 'normal',
        retry: { maxAttempts: 4, retryOn: ['lost', 'failed'], backoffSeconds: 30 },
      });
      request.flush(jobFixture({ id: JOB_ID }));
      await settle();
      expect(confirm).not.toHaveBeenCalled();
    });

    it('keeps a start time that is still ahead', async () => {
      const { clickCreate } = await openClone(source({ startAt: '2999-01-01T00:00:00Z' }));

      clickCreate();
      const request = submitRequest();
      expect(request.request.body).toMatchObject({
        startAt: new Date('2999-01-01T00:00:00Z').toISOString(),
      });
      request.flush(jobFixture({ id: JOB_ID }));
    });

    it('loads the job even when it is cached, since the cache has no description', async () => {
      TestBed.inject(JobsStore).upsert([source()]);
      const { clickCreate } = await open(`/jobs/new?from=${SOURCE_ID}`);
      backend.expectOne(`/api/jobs/${SOURCE_ID}`).flush({
        ...source({ name: 'Nightly', tags: ['backup'] }),
        description: 'Copies data.',
        attempts: [],
      });
      await new Promise((resolve) => setTimeout(resolve));

      clickCreate();
      const request = submitRequest();
      expect(request.request.body).toMatchObject({
        name: 'Nightly',
        description: 'Copies data.',
        tags: ['backup'],
      });
      request.flush(jobFixture({ id: JOB_ID }));
    });

    it('shows that the job is loading, and survives a reload of the address', async () => {
      const { settle } = await open(`/jobs/new?from=${SOURCE_ID}`);
      expect(cloneNote('loading')).not.toBeNull();
      expect(pageElement().querySelector('form')).toBeNull();

      backend.expectOne(`/api/jobs/${SOURCE_ID}`).flush({ ...source(), attempts: [] });
      await settle();

      expect(cloneNote('ready')).not.toBeNull();
      expect(commandValue()).toBe('echo again');
    });

    it('falls back to an empty form when the job cannot be loaded, without a snack bar', async () => {
      const { settle } = await open(`/jobs/new?from=${SOURCE_ID}`);

      backend
        .expectOne(`/api/jobs/${SOURCE_ID}`)
        .flush({ title: 'Not Found', status: 404 }, { status: 404, statusText: 'Not Found' });
      await settle();

      expect(cloneNote('failed')).not.toBeNull();
      expect(commandValue()).toBe('');
      expect(notifier.error).not.toHaveBeenCalled();
    });

    it('offers to retry loading the job to copy', async () => {
      const { settle } = await open(`/jobs/new?from=${SOURCE_ID}`);
      backend
        .expectOne(`/api/jobs/${SOURCE_ID}`)
        .flush(null, { status: 500, statusText: 'Server Error' });
      await settle();

      cloneNote('failed')?.querySelector('button')?.click();
      TestBed.tick();
      backend.expectOne(`/api/jobs/${SOURCE_ID}`).flush({ ...source(), attempts: [] });
      await settle();

      expect(cloneNote('failed')).toBeNull();
      expect(commandValue()).toBe('echo again');
    });

    it('decides about the start time by the app clock', async () => {
      vi.spyOn(TestBed.inject(Clock), 'now').mockReturnValue(Date.parse('3000-01-01T00:00:00Z'));
      const { clickCreate } = await openClone(source({ startAt: '2999-01-01T00:00:00Z' }));

      clickCreate();
      const request = submitRequest();
      expect(request.request.body).toMatchObject({ startAt: null });
      request.flush(jobFixture({ id: JOB_ID }));
    });

    it('asks before leaving only when the clone was changed, also for a plain New job link', async () => {
      const { harness, typeCommand, settle } = await openClone(source());

      await harness.navigateByUrl('/jobs');
      expect(confirm).not.toHaveBeenCalled();

      await harness.navigateByUrl(`/jobs/new?from=${SOURCE_ID}`);
      backend.expectOne(`/api/jobs/${SOURCE_ID}`).flush({ ...source(), attempts: [] });
      await settle();
      await typeCommand('echo changed');
      await harness.navigateByUrl('/jobs/new');

      expect(confirm).toHaveBeenCalledOnce();
      expect(TestBed.inject(Router).url).toBe(`/jobs/new?from=${SOURCE_ID}`);

      confirm.mockReturnValue(true);
      await harness.navigateByUrl('/jobs/new');
      expect(commandValue()).toBe('');
      expect(cloneNote('ready')).toBeNull();
    });
  });
});
