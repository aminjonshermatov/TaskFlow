import { Component } from '@angular/core';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DeferBlockBehavior, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { CONFIRM } from '@core/browser/confirm';
import { APP_CONFIG } from '@core/config/app-config';
import { provideWorkerLimitsStub } from '@entities/job/testing/worker-limits-stub';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { provideIcons } from '@core/icons/icons';
import { Notifier } from '@core/notifications/notifier';
import type { Template } from '@entities/template/model/template';
import {
  EDITOR_SETTINGS_EVENTS,
  EDITOR_SETTINGS_KEY,
  EDITOR_SETTINGS_STORAGE,
} from '@shared/ui/code-editor/editor-settings';
import { EditorCanvas } from './editor-canvas';
import { COPY_SUFFIX, EDITOR_MESSAGES } from './template-editor-page';
import type TemplateEditorPage from './template-editor-page';

@Component({ template: '' })
class Stub {}

const TEMPLATE: Template = {
  id: '0194f3a2-0000-7000-8000-0000000000c1',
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
    layout: { build: { x: 0, y: 0 } },
    definition: { tasks: [{ key: 'build', command: 'make', timeoutSeconds: 60 }] },
  },
};

const validation = (errors: Record<string, string[]>) => ({
  type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
  title: 'One or more validation errors occurred.',
  status: 400,
  errors,
});

describe('TemplateEditorPage', () => {
  let backend: HttpTestingController;
  let confirm: ReturnType<typeof vi.fn<(message: string) => boolean>>;
  let notifier: { error: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    confirm = vi.fn<(message: string) => boolean>(() => false);
    notifier = { error: vi.fn() };
    const settings = new Map([[EDITOR_SETTINGS_KEY, '{"template":""}']]);
    TestBed.configureTestingModule({
      deferBlockBehavior: DeferBlockBehavior.Manual,
      providers: [
        provideRouter(
          [
            { path: 'templates', loadChildren: () => import('../templates.routes') },
            { path: 'done', component: Stub },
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
        { provide: CONFIRM, useValue: confirm },
        {
          provide: EDITOR_SETTINGS_STORAGE,
          useValue: { getItem: (key: string) => settings.get(key) ?? null, setItem: vi.fn() },
        },
        { provide: EDITOR_SETTINGS_EVENTS, useValue: null },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  async function open(url: string) {
    const harness = await RouterTestingHarness.create(url);
    const root = (): HTMLElement => harness.routeNativeElement ?? document.body;
    const settle = async (): Promise<void> => {
      await new Promise((resolve) => setTimeout(resolve));
      await harness.fixture.whenStable();
    };
    const canvas = (): EditorCanvas =>
      harness.routeDebugElement?.query(By.directive(EditorCanvas))
        .componentInstance as EditorCanvas;
    const click = async (selector: string): Promise<void> => {
      root().querySelector<HTMLElement>(selector)?.click();
      await settle();
    };
    const type = async (selector: string, value: string): Promise<void> => {
      const input = root().querySelector<HTMLInputElement>(selector);
      if (input === null) {
        throw new Error(`${selector} not found`);
      }
      input.value = value;
      input.dispatchEvent(new Event('input'));
      await settle();
    };
    const page = (): TemplateEditorPage =>
      harness.routeDebugElement?.componentInstance as TemplateEditorPage;
    return { harness, root, settle, canvas, click, type, page };
  }

  const nodes = (root: HTMLElement): HTMLElement[] => [
    ...root.querySelectorAll<HTMLElement>('.tf-editor-canvas__node'),
  ];

  it('creates a template from a graph built in the editor', async () => {
    const { root, settle, canvas, click, type } = await open('/templates/new');
    await settle();
    await type('.tf-editor__name', 'deploy');
    await click('.tf-editor__add');
    expect(nodes(root())).toHaveLength(2);
    await type('.tf-editor__key', 'ship');
    const [first, second] = nodes(root()).map((node) => node.getAttribute('data-task') ?? '');
    canvas().connect.emit({ parent: first ?? '', child: second ?? '' });
    await settle();
    expect(root().querySelectorAll('.tf-editor-canvas__edge')).toHaveLength(1);
    await click('.tf-editor__remove');
    expect(root().querySelectorAll('.tf-editor-canvas__edge')).toHaveLength(0);
    canvas().connect.emit({ parent: first ?? '', child: second ?? '' });
    await settle();
    canvas().choose.emit(null);
    await settle();
    await click('.tf-editor__add-param');
    await type('.tf-editor__param-name', 'env');

    await click('.tf-editor__save');
    const request = backend.expectOne({ method: 'POST', url: '/api/templates' });
    const body = request.request.body as {
      name: string;
      definition: { tasks: { key: string; dependsOn?: string[] }[] };
      params: unknown[];
      layout: Record<string, unknown>;
    };
    expect(body.name).toBe('deploy');
    expect(body.definition.tasks.map((task) => [task.key, task.dependsOn ?? []])).toEqual([
      ['task-1', []],
      ['ship', ['task-1']],
    ]);
    expect(body.params).toEqual([{ name: 'env' }]);
    expect(Object.keys(body.layout)).toEqual(['task-1', 'ship']);
    request.flush(TEMPLATE, { status: 201, statusText: 'Created' });
    await settle();
    await settle();

    expect(TestBed.inject(Router).url).toBe(`/templates/${TEMPLATE.id}`);
    expect(confirm).not.toHaveBeenCalled();
    backend.match(() => true);
  });

  it('fits the graph from an icon button that has a name', async () => {
    const { root, settle, canvas, click } = await open('/templates/new');
    await settle();
    const fit = vi.spyOn(canvas(), 'fitToContent');

    await click('.tf-editor__fit');

    expect(fit).toHaveBeenCalledOnce();
    const button = root().querySelector('.tf-editor__fit');
    expect(button?.getAttribute('aria-label')).toBeTruthy();
    expect(button?.querySelector('mat-icon svg')).not.toBeNull();
  });

  it('adds and removes dependencies from the task panel without the mouse', async () => {
    const { root, settle, click } = await open('/templates/new');
    await settle();
    await click('.tf-editor__add');
    await click('.tf-editor__add');
    const parents = (): HTMLInputElement[] => [
      ...root().querySelectorAll<HTMLInputElement>('.tf-editor__parents input'),
    ];
    expect(parents()).toHaveLength(2);

    parents()[0]?.click();
    await settle();
    expect(root().querySelectorAll('.tf-editor-canvas__edge')).toHaveLength(1);
    expect(parents()[0]?.checked).toBe(true);

    nodes(root())[0]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    await settle();
    expect(parents().map((input) => input.disabled)).toEqual([false, true]);

    nodes(root())[2]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    await settle();
    parents()[0]?.click();
    await settle();
    expect(root().querySelectorAll('.tf-editor-canvas__edge')).toHaveLength(0);
  });

  it('opens a copy of a version as a new template', async () => {
    const { root, settle, click } = await open(`/templates/new?from=${TEMPLATE.id}&version=1`);
    backend.expectOne(`/api/templates/${TEMPLATE.id}`).flush(TEMPLATE);
    await settle();
    backend.expectOne(`/api/templates/${TEMPLATE.id}/versions/1`).flush({
      ...TEMPLATE.version,
      version: 1,
      definition: { tasks: [{ key: 'old', command: 'echo v1', timeoutSeconds: 10 }] },
      layout: {},
    });
    await settle();

    expect(root().querySelector<HTMLInputElement>('.tf-editor__name')?.value).toBe(
      `deploy${COPY_SUFFIX}`,
    );
    expect(nodes(root()).map((node) => node.getAttribute('aria-label'))).toEqual(['old']);
    await click('.tf-editor__save');
    const create = backend.expectOne({ method: 'POST', url: '/api/templates' });
    expect(create.request.body).toMatchObject({
      name: `deploy${COPY_SUFFIX}`,
      params: [{ name: 'env', required: true }],
    });
    backend.match(() => true);
  });

  it('highlights the edges of the hovered node and dims the rest', async () => {
    const { root, settle, canvas, click } = await open('/templates/new');
    await settle();
    await click('.tf-editor__add');
    await click('.tf-editor__add');
    const [a, b, c] = nodes(root()).map((node) => node.getAttribute('data-task') ?? '');
    canvas().connect.emit({ parent: a ?? '', child: b ?? '' });
    canvas().connect.emit({ parent: b ?? '', child: c ?? '' });
    canvas().choose.emit(null);
    await settle();

    nodes(root())[0]?.dispatchEvent(new PointerEvent('pointerenter'));
    await settle();

    const edges = [...root().querySelectorAll('.tf-editor-canvas__edge')];
    expect(edges.map((edge) => edge.classList.contains('tf-editor-canvas__edge--active'))).toEqual([
      true,
      false,
    ]);
    expect(edges.map((edge) => edge.classList.contains('tf-editor-canvas__edge--dim'))).toEqual([
      false,
      true,
    ]);
  });

  it('selects several tasks, moves them together and deletes them at once', async () => {
    const { root, settle, click } = await open('/templates/new');
    await settle();
    await click('.tf-editor__add');
    await click('.tf-editor__add');
    const svg = root().querySelector<SVGSVGElement>('.tf-editor-canvas__svg');
    svg?.dispatchEvent(new KeyboardEvent('keydown', { key: 'a', ctrlKey: true, bubbles: true }));
    await settle();
    expect(root().querySelectorAll('.tf-editor-canvas__node--selected')).toHaveLength(3);
    expect(root().querySelector('.tf-editor__title')?.textContent).toContain('3');

    const before = nodes(root()).map((node) => node.getAttribute('transform'));
    nodes(root())[1]?.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }),
    );
    await settle();
    const after = nodes(root()).map((node) => node.getAttribute('transform'));
    expect(after.every((value, index) => value !== before[index])).toBe(true);

    nodes(root())[0]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Delete', bubbles: true }));
    await settle();
    expect(nodes(root())).toHaveLength(0);
  });

  it('copies tasks with the keyboard, but leaves the shortcut to the fields', async () => {
    const { root, settle, type } = await open('/templates/new');
    await settle();
    const press = async (target: Element | null, key: string): Promise<boolean> => {
      const event = new KeyboardEvent('keydown', {
        key,
        ctrlKey: true,
        bubbles: true,
        cancelable: true,
      });
      target?.dispatchEvent(event);
      await settle();
      return event.defaultPrevented;
    };
    const node = nodes(root())[0] ?? null;
    expect(await press(node, 'v')).toBe(false);
    node?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    await settle();
    await type('.tf-editor__key', 'build');

    const field = root().querySelector('.tf-editor__key');
    expect(await press(field, 'c')).toBe(false);
    expect(await press(document.body, 'v')).toBe(false);

    expect(await press(node, 'c')).toBe(true);
    expect(await press(document.body, 'v')).toBe(true);
    expect(await press(field, 'v')).toBe(false);
    expect(nodes(root()).map((item) => item.getAttribute('aria-label'))).toEqual([
      'build',
      'build-copy',
    ]);
    expect(nodes(root())[1]?.getAttribute('aria-pressed')).toBe('true');
  });

  it('selects all and deletes without the focus on the canvas, but not from a field', async () => {
    const { root, settle, click } = await open('/templates/new');
    await settle();
    await click('.tf-editor__add');
    const press = async (target: Element | null, init: KeyboardEventInit): Promise<void> => {
      target?.dispatchEvent(
        new KeyboardEvent('keydown', { ...init, bubbles: true, cancelable: true }),
      );
      await settle();
    };
    const selected = (): number =>
      root().querySelectorAll('.tf-editor-canvas__node--selected').length;
    const field = root().querySelector('.tf-editor__key');

    await press(field, { key: 'a', ctrlKey: true });
    await press(field, { key: 'Delete' });
    expect(selected()).toBe(1);
    expect(nodes(root())).toHaveLength(2);

    await press(root().querySelector('.tf-editor__add'), { key: 'a', ctrlKey: true });
    expect(selected()).toBe(2);
    await press(document.body, { key: 'Delete' });
    expect(nodes(root())).toHaveLength(0);
  });

  it('deletes several selected tasks from the panel', async () => {
    const { root, settle, canvas, click } = await open('/templates/new');
    await settle();
    await click('.tf-editor__add');
    const [first, second] = nodes(root()).map((node) => node.getAttribute('data-task') ?? '');
    canvas().choose.emit({ kind: 'tasks', ids: [first ?? '', second ?? ''] });
    await settle();
    await click('.tf-editor__remove-many');

    expect(nodes(root())).toHaveLength(0);
  });

  it('does not send a graph with a bad key and selects that task', async () => {
    const { root, settle, type, click } = await open('/templates/new');
    await settle();
    await type('.tf-editor__name', 'broken');
    nodes(root())[0]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    await settle();
    await type('.tf-editor__key', 'Bad Key');

    await click('.tf-editor__save');

    backend.expectNone('/api/templates');
    expect(nodes(root())[0]?.classList).toContain('tf-editor-canvas__node--invalid');
    expect(root().querySelector('.tf-editor__failure')?.textContent).toContain(
      EDITOR_MESSAGES.invalid,
    );
  });

  it('saves a new version on the latest base and shows server errors at the task', async () => {
    const { root, settle, click } = await open(`/templates/${TEMPLATE.id}/edit`);
    backend.expectOne(`/api/templates/${TEMPLATE.id}`).flush(TEMPLATE);
    await settle();
    expect(nodes(root()).map((node) => node.getAttribute('aria-label'))).toEqual(['build']);

    await click('.tf-editor__save');
    const save = backend.expectOne({
      method: 'POST',
      url: `/api/templates/${TEMPLATE.id}/versions`,
    });
    expect(save.request.body).toMatchObject({
      baseVersion: 2,
      params: [{ name: 'env', required: true }],
    });
    save.flush(validation({ 'Definition.Tasks[0].Command': ['Command is required.'] }), {
      status: 400,
      statusText: 'Bad Request',
    });
    await settle();

    expect(nodes(root())[0]?.classList).toContain('tf-editor-canvas__node--invalid');
    expect(root().querySelector('.tf-editor__task-error')?.textContent).toContain(
      'Command is required.',
    );
    expect(notifier.error).not.toHaveBeenCalled();
  });

  it('keeps the priority of the run and saves the one chosen for a task', async () => {
    const { root, settle, click } = await open(`/templates/${TEMPLATE.id}/edit`);
    const { version } = TEMPLATE;
    backend.expectOne(`/api/templates/${TEMPLATE.id}`).flush({
      ...TEMPLATE,
      version: { ...version, definition: { ...version.definition, priority: 'low' } },
    });
    await settle();
    const selected = (selector: string): string | undefined =>
      root().querySelector<HTMLSelectElement>(`${selector} select`)?.value;
    const choose = async (selector: string, value: string): Promise<void> => {
      const select = root().querySelector<HTMLSelectElement>(`${selector} select`);
      if (select === null) {
        throw new Error(`${selector} not found`);
      }
      select.value = value;
      select.dispatchEvent(new Event('change'));
      await settle();
    };
    expect(selected('.tf-editor__priority')).toBe('low');

    nodes(root())[0]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    await settle();
    expect(selected('.tf-editor__panel tf-job-priority-select')).toBe('');

    await choose('.tf-editor__panel tf-job-priority-select', 'high');
    await click('.tf-editor__save');
    const save = backend.expectOne({
      method: 'POST',
      url: `/api/templates/${TEMPLATE.id}/versions`,
    });
    expect(save.request.body).toMatchObject({
      definition: { priority: 'low', tasks: [{ priority: 'high' }] },
    });
  });

  it('explains a stale base after another save', async () => {
    const { root, settle, click } = await open(`/templates/${TEMPLATE.id}/edit`);
    backend.expectOne(`/api/templates/${TEMPLATE.id}`).flush(TEMPLATE);
    await settle();

    await click('.tf-editor__save');
    backend
      .expectOne({ method: 'POST', url: `/api/templates/${TEMPLATE.id}/versions` })
      .flush(
        { title: 'The template has a newer version.', status: 409 },
        { status: 409, statusText: 'Conflict' },
      );
    await settle();

    expect(root().querySelector('.tf-editor__failure')?.textContent).toContain(
      EDITOR_MESSAGES.stale,
    );
  });

  it('says the template is archived when that is why saving failed', async () => {
    const { root, settle, click } = await open(`/templates/${TEMPLATE.id}/edit`);
    backend.expectOne(`/api/templates/${TEMPLATE.id}`).flush(TEMPLATE);
    await settle();

    await click('.tf-editor__save');
    backend
      .expectOne({ method: 'POST', url: `/api/templates/${TEMPLATE.id}/versions` })
      .flush(
        { title: 'The template is archived.', status: 409 },
        { status: 409, statusText: 'Conflict' },
      );
    await settle();

    expect(root().querySelector('.tf-editor__failure')?.textContent).toContain(
      EDITOR_MESSAGES.archived,
    );
  });

  it('asks before leaving with unsaved changes and moves nodes with the keyboard', async () => {
    const { root, settle, page } = await open(`/templates/${TEMPLATE.id}/edit`);
    backend.expectOne(`/api/templates/${TEMPLATE.id}`).flush(TEMPLATE);
    await settle();
    expect(page().canLeave()).toBe(true);

    nodes(root())[0]?.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'ArrowRight', shiftKey: true, bubbles: true }),
    );
    await settle();

    expect(nodes(root())[0]?.getAttribute('transform')).toBe('translate(32 0)');
    expect(page().canLeave()).toBe(false);
    expect(confirm).toHaveBeenCalledWith(EDITOR_MESSAGES.leave);
  });
});
