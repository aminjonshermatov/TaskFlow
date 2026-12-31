import {
  Component,
  DOCUMENT,
  Injector,
  computed,
  inject,
  input,
  numberAttribute,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { Router, RouterLink } from '@angular/router';
import fitScreen from '@material-symbols/svg-400/outlined/fit_screen.svg';
import { Api } from '@core/api/generated/api';
import { createTemplate } from '@core/api/generated/fn/templates/create-template';
import { createTemplateVersion } from '@core/api/generated/fn/templates/create-template-version';
import { getTemplate } from '@core/api/generated/fn/templates/get-template';
import { getTemplateVersion } from '@core/api/generated/fn/templates/get-template-version';
import { TaskClipboard } from './task-clipboard';
import { isCtrlShortcut, isEditable } from '@shared/keyboard/shortcut';
import { registerIcons } from '@core/icons/icons';
import { CONFIRM } from '@core/browser/confirm';
import { ApiError, toUserError } from '@core/http/api-error';
import { SHOWS_OWN_ERRORS } from '@core/http/request-options';
import type { JobPriority } from '@entities/job/model/job-priority';
import { JobPrioritySelect } from '@entities/job/ui/job-priority-select';
import { JobSpecForm } from '@entities/job/ui/job-spec-form';
import { RunLayoutEngine } from '@entities/run/data/run-layout-engine';
import type { TriggerRule } from '@entities/run/model/run';
import { layoutRequest } from '@entities/run/model/run-layout';
import { TRIGGER_RULE_TEXT } from '@entities/run/ui/run-task-deps';
import {
  PARAM_ENV_PREFIX,
  PARAM_NAME_PATTERN,
  TEMPLATE_NAME_MAX,
  type Template,
} from '@entities/template/model/template';
import { ErrorText, type UserError } from '@shared/ui/error-text';
import {
  type Observable,
  catchError,
  firstValueFrom,
  fromEvent,
  map,
  of,
  startWith,
  switchMap,
} from 'rxjs';
import { EditorCanvas, type EditorSelection, selectedIds, selectionOf } from './editor-canvas';
import {
  type EditorEdge,
  type EditorParam,
  type EditorTask,
  NEW_TASK_GAP,
  edgeProblem,
  fromVersion,
  keyProblem,
  localId,
  newTask,
  nextKey,
  paramsFromVersion,
  snap,
  toDefinition,
  toLayout,
  toParams,
} from './editor-model';

export const EDITOR_MESSAGES = {
  keyPattern: $localize`:@@editor.key.pattern:Ключ — 1–64 символа: a-z, 0-9, «_» и «-».`,
  keyDuplicate: $localize`:@@editor.key.duplicate:Такой ключ уже есть.`,
  paramName: $localize`:@@editor.param.name:Имя — строчные латинские буквы, цифры и «_», с буквы, до 32 символов.`,
  paramDuplicate: $localize`:@@editor.param.duplicate:Такой параметр уже есть.`,
  nameRequired: $localize`:@@editor.name.required:Нужно имя шаблона.`,
  invalid: $localize`:@@editor.invalid:Исправьте отмеченные задачи и поля — шаблон не сохранён.`,
  server: $localize`:@@editor.server:Сервер не принял шаблон.`,
  archived: $localize`:@@editor.archived:Шаблон убрали в архив — новую версию сохранить нельзя. Восстановите его или сохраните копию.`,
  stale: $localize`:@@editor.stale:Пока вы редактировали, сохранили другую версию. Откройте её заново и повторите изменения.`,
  leave: $localize`:@@editor.leave:Изменения шаблона не сохранены. Уйти и потерять их?`,
  layoutFailed: $localize`:@@editor.layoutFailed:Не удалось разложить граф.`,
} as const;

export const RULE_OPTIONS: readonly TriggerRule[] = [
  'all_success',
  'all_done',
  'any_success',
  'any_done',
];

type Loaded =
  | { readonly kind: 'loading' }
  | { readonly kind: 'ready'; readonly template: Template | null; readonly copyOf: Template | null }
  | { readonly kind: 'failed'; readonly error: UserError };

const CONFLICT = 409;
const ARCHIVED_TITLE = 'The template is archived.';

export const COPY_SUFFIX = $localize`:@@editor.copySuffix: (копия)`;

interface EditorSource {
  readonly id: string | undefined;
  readonly from: string | undefined;
  readonly version: number | undefined;
}

@Component({
  selector: 'tf-template-editor-page',
  imports: [
    EditorCanvas,
    ErrorText,
    JobPrioritySelect,
    JobSpecForm,
    MatButton,
    MatIcon,
    MatIconButton,
    RouterLink,
  ],
  templateUrl: './template-editor-page.html',
  styleUrl: './template-editor-page.scss',
  host: { '(window:beforeunload)': 'onBeforeUnload($event)' },
})
export default class TemplateEditorPage {
  readonly id = input<string>();
  readonly from = input<string>();
  readonly version = input<number | undefined, unknown>(undefined, {
    transform: (value: unknown) =>
      value === undefined || value === null || value === '' ? undefined : numberAttribute(value),
  });

  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly confirm = inject(CONFIRM);
  private readonly layouts = inject(RunLayoutEngine);
  private readonly clipboard = inject(TaskClipboard);
  private readonly canvas = viewChild(EditorCanvas);

  protected readonly envPrefix = PARAM_ENV_PREFIX;
  protected readonly nameMax = TEMPLATE_NAME_MAX;
  protected readonly ruleOptions = RULE_OPTIONS;
  protected readonly ruleText = TRIGGER_RULE_TEXT;
  protected readonly messages = EDITOR_MESSAGES;

  protected readonly name = signal('');
  protected readonly description = signal('');
  protected readonly note = signal('');
  protected readonly priority = signal<JobPriority>('normal');
  protected readonly tasks = signal<readonly EditorTask[]>([]);
  protected readonly edges = signal<readonly EditorEdge[]>([]);
  protected readonly params = signal<readonly EditorParam[]>([]);
  protected readonly selection = signal<EditorSelection | null>(null);
  private baseVersion = 0;
  private templateId: string | null = null;
  private initial = '';
  private saved = false;

  protected readonly fieldErrors = signal<Readonly<Record<string, readonly string[]>>>({});
  protected readonly taskErrors = signal<Readonly<Record<string, readonly string[]>>>({});
  protected readonly failure = signal<UserError | null>(null);
  protected readonly saving = signal(false);
  protected readonly checked = signal(false);

  protected readonly loaded = toSignal(
    toObservable(
      computed(
        (): EditorSource => ({ id: this.id(), from: this.from(), version: this.version() }),
        { equal: (a, b) => a.id === b.id && a.from === b.from && a.version === b.version },
      ),
    ).pipe(switchMap((source) => this.load(source))),
    { initialValue: { kind: 'loading' } satisfies Loaded },
  );

  protected readonly selectedTask = computed(() => {
    const selection = this.selection();
    return selection?.kind === 'task'
      ? (this.tasks().find((task) => task.id === selection.id) ?? null)
      : null;
  });
  protected readonly selectedCount = computed(() => {
    const selection = this.selection();
    return selection?.kind === 'tasks' ? selection.ids.length : 0;
  });
  protected readonly selectedEdge = computed(() => {
    const selection = this.selection();
    if (selection?.kind !== 'edge') {
      return null;
    }
    const keyOf = (id: string): string =>
      this.tasks()
        .find((task) => task.id === id)
        ?.key() ?? '';
    return { parent: keyOf(selection.parent), child: keyOf(selection.child) };
  });

  protected readonly invalidTasks = computed((): ReadonlySet<string> => {
    const tasks = this.tasks();
    const errors = this.taskErrors();
    const checked = this.checked();
    return new Set(
      tasks
        .filter(
          (task) =>
            keyProblem(tasks, task) !== null ||
            (errors[task.id]?.length ?? 0) > 0 ||
            (checked && task.spec().invalid()),
        )
        .map((task) => task.id),
    );
  });

  protected readonly selectedKeyProblem = computed(() => {
    const task = this.selectedTask();
    const problem = task === null ? null : keyProblem(this.tasks(), task);
    return problem === 'pattern'
      ? EDITOR_MESSAGES.keyPattern
      : problem === 'duplicate'
        ? EDITOR_MESSAGES.keyDuplicate
        : null;
  });

  protected readonly selectedParents = computed(() => {
    const task = this.selectedTask();
    if (task === null) {
      return [];
    }
    const byId = new Map(this.tasks().map((other) => [other.id, other]));
    return this.edges()
      .filter((edge) => edge.child === task.id)
      .map((edge) => byId.get(edge.parent)?.key() ?? '');
  });

  protected readonly parentOptions = computed(() => {
    const task = this.selectedTask();
    if (task === null) {
      return [];
    }
    const edges = this.edges();
    return this.tasks()
      .filter((other) => other !== task)
      .map((other) => {
        const linked = edges.some((edge) => edge.parent === other.id && edge.child === task.id);
        return {
          id: other.id,
          key: other.key(),
          linked,
          blocked: !linked && edgeProblem(edges, other.id, task.id) !== null,
        };
      });
  });

  protected toggleParent(child: EditorTask, parent: string, linked: boolean): void {
    if (linked) {
      if (edgeProblem(this.edges(), parent, child.id) === null) {
        this.edges.update((edges) => [...edges, { parent, child: child.id }]);
      }
      return;
    }
    this.edges.update((edges) =>
      edges.filter((edge) => edge.parent !== parent || edge.child !== child.id),
    );
  }

  protected shownParamProblem(param: EditorParam): string | null {
    return param.name === '' && !this.checked() ? null : this.paramProblem(param);
  }

  protected paramProblem(param: EditorParam): string | null {
    if (!PARAM_NAME_PATTERN.test(param.name.trim())) {
      return EDITOR_MESSAGES.paramName;
    }
    return this.params().some((other) => other !== param && other.name.trim() === param.name.trim())
      ? EDITOR_MESSAGES.paramDuplicate
      : null;
  }

  protected text(event: Event): string {
    return (event.target as HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement).value;
  }

  protected isChecked(event: Event): boolean {
    return (event.target as HTMLInputElement).checked;
  }

  protected addTask(): void {
    const tasks = this.tasks();
    const center = this.canvas()?.visibleCenter() ?? { x: 16, y: 16 };
    const offset = (tasks.length % 5) * (NEW_TASK_GAP / 2);
    const task = newTask(this.injector, {
      key: nextKey(tasks),
      position: { x: snap(center.x + offset), y: snap(center.y + offset) },
    });
    this.tasks.set([...tasks, task]);
    this.selection.set({ kind: 'task', id: task.id });
  }

  protected connect(edge: EditorEdge): void {
    this.edges.update((edges) => [...edges, edge]);
    this.selection.set({ kind: 'edge', parent: edge.parent, child: edge.child });
  }

  protected removeSelected(): void {
    const selection = this.selection();
    if (selection === null) {
      return;
    }
    if (selection.kind === 'edge') {
      this.edges.update((edges) =>
        edges.filter((edge) => edge.parent !== selection.parent || edge.child !== selection.child),
      );
    } else {
      const removed = new Set(selectedIds(selection));
      this.tasks.update((tasks) => tasks.filter((task) => !removed.has(task.id)));
      this.edges.update((edges) =>
        edges.filter((edge) => !removed.has(edge.parent) && !removed.has(edge.child)),
      );
    }
    this.selection.set(null);
  }

  protected setKey(task: EditorTask, event: Event): void {
    task.key.set(this.text(event));
    this.clearTaskErrors(task.id);
  }

  protected setRule(task: EditorTask, event: Event): void {
    task.rule.set(this.text(event) as TriggerRule);
  }

  protected setParentOutputs(task: EditorTask, value: 'all' | 'none'): void {
    task.parentOutputs.set(value);
  }

  protected isSelectionList(task: EditorTask): boolean {
    return typeof task.parentOutputs() !== 'string';
  }

  protected addParam(): void {
    this.params.update((params) => [
      ...params,
      { id: localId('param'), name: '', description: '', value: '', required: false },
    ]);
  }

  protected updateParam(param: EditorParam, change: Partial<Omit<EditorParam, 'id'>>): void {
    this.params.update((params) =>
      params.map((other) => (other === param ? { ...other, ...change } : other)),
    );
  }

  protected removeParam(param: EditorParam): void {
    this.params.update((params) => params.filter((other) => other !== param));
  }

  protected async arrange(): Promise<void> {
    const tasks = this.tasks();
    try {
      const layout = await this.layouts.layout(
        layoutRequest({
          tasks: tasks.map((task) => ({ key: task.id, jobId: task.id })),
          edges: this.edges().map((edge) => [edge.parent, edge.child]),
        }),
      );
      const byId = new Map(layout.nodes.map((node) => [node.jobId, node]));
      for (const task of tasks) {
        const node = byId.get(task.id);
        if (node !== undefined) {
          task.position.set({ x: snap(node.x), y: snap(node.y) });
        }
      }
      this.canvas()?.fitToContent();
    } catch {
      this.failure.set({ message: EDITOR_MESSAGES.layoutFailed, detail: null });
    }
  }

  constructor() {
    registerIcons({ fit_screen: fitScreen });
    fromEvent<KeyboardEvent>(inject(DOCUMENT), 'keydown')
      .pipe(takeUntilDestroyed())
      .subscribe((event) => {
        this.onShortcut(event);
      });
  }

  private onShortcut(event: KeyboardEvent): void {
    if (event.defaultPrevented || isEditable(event.target)) {
      return;
    }
    if (isCtrlShortcut(event, 'c')) {
      const ids = selectedIds(this.selection());
      const readsText =
        !(event.target instanceof SVGElement) && document.getSelection()?.isCollapsed === false;
      if (ids.length > 0 && !readsText) {
        event.preventDefault();
        this.clipboard.copy({ tasks: this.tasks(), edges: this.edges() }, ids);
      }
      return;
    }
    if (isCtrlShortcut(event, 'v')) {
      this.pasteTasks(event);
      return;
    }
    if (isCtrlShortcut(event, 'a') && this.tasks().length > 0) {
      event.preventDefault();
      this.selection.set(selectionOf(this.tasks().map((task) => task.id)));
      return;
    }
    if ((event.key === 'Delete' || event.key === 'Backspace') && this.selection() !== null) {
      event.preventDefault();
      this.removeSelected();
    }
  }

  private pasteTasks(event: KeyboardEvent): void {
    const graph = { tasks: this.tasks(), edges: this.edges() };
    const added =
      this.loaded().kind === 'ready'
        ? this.clipboard.paste(this.injector, graph, COPY_SUFFIX)
        : null;
    if (added === null) {
      return;
    }
    event.preventDefault();
    this.tasks.set([...graph.tasks, ...added.tasks]);
    this.edges.set([...graph.edges, ...added.edges]);
    this.selection.set(selectionOf(added.tasks.map((task) => task.id)));
  }

  protected readonly fitLabel = $localize`:@@editor.fit:Вписать в экран`;

  protected fit(): void {
    this.canvas()?.fitToContent();
  }

  protected async save(): Promise<void> {
    if (this.saving()) {
      return;
    }
    this.checked.set(true);
    this.failure.set(null);
    this.fieldErrors.set({});
    this.taskErrors.set({});
    for (const task of this.tasks()) {
      task.spec().markAsTouched();
    }
    const firstInvalid = this.tasks().find((task) => this.invalidTasks().has(task.id));
    const paramsInvalid = this.params().some((param) => this.paramProblem(param) !== null);
    const nameMissing = this.name().trim() === '';
    if (firstInvalid !== undefined || paramsInvalid || nameMissing || this.tasks().length === 0) {
      if (nameMissing) {
        this.fieldErrors.set({ Name: [EDITOR_MESSAGES.nameRequired] });
      }
      if (firstInvalid !== undefined) {
        this.selection.set({ kind: 'task', id: firstInvalid.id });
      }
      this.failure.set({ message: EDITOR_MESSAGES.invalid, detail: null });
      return;
    }

    const graph = { tasks: this.tasks(), edges: this.edges() };
    const sentIds = graph.tasks.map((task) => task.id);
    const definition = toDefinition(graph, this.priority());
    const layout = toLayout(graph);
    const params = toParams(this.params());
    const note = this.note().trim();
    this.saving.set(true);
    try {
      const id = this.templateId;
      const description = this.description().trim();
      const result =
        id === null
          ? await firstValueFrom(
              this.api
                .invoke(
                  createTemplate,
                  {
                    body: {
                      name: this.name().trim(),
                      definition,
                      params,
                      layout,
                      ...(description === '' ? {} : { description }),
                      ...(note === '' ? {} : { note }),
                    },
                  },
                  SHOWS_OWN_ERRORS,
                )
                .pipe(map((template) => template.id)),
            )
          : await firstValueFrom(
              this.api
                .invoke(
                  createTemplateVersion,
                  {
                    templateId: id,
                    body: {
                      baseVersion: this.baseVersion,
                      definition,
                      params,
                      layout,
                      ...(note === '' ? {} : { note }),
                    },
                  },
                  SHOWS_OWN_ERRORS,
                )
                .pipe(map(() => id)),
            );
      this.saved = true;
      await this.router.navigate(['/templates', result]);
    } catch (error: unknown) {
      this.failed(error, sentIds);
    } finally {
      this.saving.set(false);
    }
  }

  canLeave(): boolean {
    return this.saved || this.snapshot() === this.initial || this.confirm(EDITOR_MESSAGES.leave);
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (!this.saved && this.snapshot() !== this.initial) {
      event.preventDefault();
    }
  }

  private snapshot(): string {
    const graph = { tasks: this.tasks(), edges: this.edges() };
    return JSON.stringify({
      name: this.name(),
      description: this.description(),
      note: this.note(),
      definition: toDefinition(graph, this.priority()),
      layout: toLayout(graph),
      params: toParams(this.params()),
    });
  }

  private clearTaskErrors(id: string): void {
    if ((this.taskErrors()[id]?.length ?? 0) > 0) {
      this.taskErrors.update((errors) => ({ ...errors, [id]: [] }));
    }
  }

  private failed(error: unknown, sentIds: readonly string[]): void {
    if (error instanceof ApiError && error.kind === 'validation') {
      const tasks = this.tasks();
      const fields: Record<string, string[]> = {};
      const byTask: Record<string, string[]> = {};
      for (const [key, messages] of Object.entries(error.fieldErrors)) {
        const task = /^Definition\.Tasks\[(\d+)\]\.?(.*)$/.exec(key);
        const sentId = task === null ? undefined : sentIds[Number(task[1])];
        const target = tasks.find((candidate) => candidate.id === sentId);
        if (target !== undefined && task !== null) {
          byTask[target.id] = [
            ...(byTask[target.id] ?? []),
            ...messages.map((message) =>
              (task[2] ?? '') === '' ? message : `${task[2] ?? ''}: ${message}`,
            ),
          ];
        } else {
          const field = key.startsWith('Params[')
            ? 'Params'
            : key.startsWith('Definition') || key.startsWith('Layout')
              ? 'Definition'
              : key;
          fields[field] = [...(fields[field] ?? []), ...messages];
        }
      }
      this.taskErrors.set(byTask);
      this.fieldErrors.set(fields);
      const first = tasks.find((task) => (byTask[task.id]?.length ?? 0) > 0);
      if (first !== undefined) {
        this.selection.set({ kind: 'task', id: first.id });
      }
      this.failure.set({ message: EDITOR_MESSAGES.server, detail: null });
      return;
    }
    if (error instanceof ApiError && error.status === CONFLICT && this.templateId !== null) {
      this.failure.set({
        message: error.title === ARCHIVED_TITLE ? EDITOR_MESSAGES.archived : EDITOR_MESSAGES.stale,
        detail: null,
      });
      return;
    }
    this.failure.set(toUserError(error));
  }

  private load(source: EditorSource): Observable<Loaded> {
    const request: Observable<{
      readonly template: Template | null;
      readonly copy: Template | null;
    }> =
      source.id !== undefined && source.id !== ''
        ? this.api
            .invoke(getTemplate, { templateId: source.id }, SHOWS_OWN_ERRORS)
            .pipe(map((template) => ({ template, copy: null })))
        : source.from !== undefined && source.from !== ''
          ? this.copyOf(source.from, source.version).pipe(map((copy) => ({ template: null, copy })))
          : of({ template: null, copy: null });
    return request.pipe(
      map(({ template, copy }): Loaded => {
        const origin = template ?? copy;
        const graph = fromVersion(this.injector, origin?.version ?? null);
        this.tasks.set(graph.tasks);
        this.edges.set(graph.edges);
        this.priority.set(origin?.version.definition.priority ?? 'normal');
        this.params.set(paramsFromVersion(origin?.version.params ?? []));
        this.name.set(template?.name ?? (copy === null ? '' : copyName(copy.name)));
        this.description.set(origin?.description ?? '');
        this.templateId = template?.id ?? null;
        this.baseVersion = template?.latestVersion ?? 0;
        this.initial = this.snapshot();
        return { kind: 'ready', template, copyOf: copy };
      }),
      startWith<Loaded>({ kind: 'loading' }),
      catchError((error: unknown) => of<Loaded>({ kind: 'failed', error: toUserError(error) })),
    );
  }

  private copyOf(templateId: string, version: number | undefined): Observable<Template> {
    const template = this.api.invoke(getTemplate, { templateId }, SHOWS_OWN_ERRORS);
    return version === undefined
      ? template
      : template.pipe(
          switchMap((latest) =>
            version === latest.latestVersion
              ? of(latest)
              : this.api
                  .invoke(getTemplateVersion, { templateId, version }, SHOWS_OWN_ERRORS)
                  .pipe(map((stored) => ({ ...latest, version: stored }))),
          ),
        );
  }
}

export function copyName(name: string): string {
  const suffix = COPY_SUFFIX;
  return name.length + suffix.length <= TEMPLATE_NAME_MAX
    ? `${name}${suffix}`
    : `${name.slice(0, TEMPLATE_NAME_MAX - suffix.length)}${suffix}`;
}
