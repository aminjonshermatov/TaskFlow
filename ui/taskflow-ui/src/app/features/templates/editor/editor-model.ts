import { type Injector, type WritableSignal, runInInjectionContext, signal } from '@angular/core';
import { type FieldTree, form } from '@angular/forms/signals';
import {
  type JobSpecDraft,
  defaultJobSpecDraft,
  draftToSpec,
  jobSpecSchema,
  specFromRequest,
  specToDraft,
  toSubmitRequest,
} from '@entities/job/model/job-spec';
import type { JobPriority } from '@entities/job/model/job-priority';
import type { TriggerRule } from '@entities/run/model/run';
import { NODE_HEIGHT, NODE_WIDTH } from '@entities/run/model/run-layout';
import type {
  NodePosition,
  TemplateParam,
  TemplateTask,
  TemplateVersion,
} from '@entities/template/model/template';

export const GRID = 8;
export const TASK_KEY_PATTERN = /^[a-z0-9_-]{1,64}$/;
export const TASK_KEY_MAX = 64;
export const NEW_TASK_GAP = 48;

export type ParentOutputs = 'all' | 'none' | readonly string[];

export interface EditorTask {
  readonly id: string;
  readonly key: WritableSignal<string>;
  readonly rule: WritableSignal<TriggerRule>;
  readonly parentOutputs: WritableSignal<ParentOutputs>;
  readonly position: WritableSignal<NodePosition>;
  readonly draft: WritableSignal<JobSpecDraft>;
  readonly spec: FieldTree<JobSpecDraft>;
}

export interface EditorEdge {
  readonly parent: string;
  readonly child: string;
}

export interface EditorParam {
  readonly id: string;
  name: string;
  description: string;
  value: string;
  required: boolean;
}

export interface EditorGraph {
  readonly tasks: readonly EditorTask[];
  readonly edges: readonly EditorEdge[];
}

let sequence = 0;

export function localId(prefix: string): string {
  sequence += 1;
  return `${prefix}-${String(sequence)}`;
}

export function snap(value: number): number {
  return Math.round(value / GRID) * GRID;
}

export function newTask(
  injector: Injector,
  init: {
    readonly key: string;
    readonly rule?: TriggerRule;
    readonly parentOutputs?: ParentOutputs;
    readonly position: NodePosition;
    readonly draft?: JobSpecDraft;
  },
): EditorTask {
  const draft = signal<JobSpecDraft>(
    init.draft ?? {
      ...defaultJobSpecDraft('true'),
      priority: null,
    },
  );
  return {
    id: localId('task'),
    key: signal(init.key),
    rule: signal(init.rule ?? 'all_success'),
    parentOutputs: signal(init.parentOutputs ?? 'all'),
    position: signal({ x: snap(init.position.x), y: snap(init.position.y) }),
    draft,
    spec: runInInjectionContext(injector, () => form(draft, jobSpecSchema)),
  };
}

export function nextKey(tasks: readonly EditorTask[]): string {
  const taken = new Set(tasks.map((task) => task.key()));
  for (let n = tasks.length + 1; ; n++) {
    const key = `task-${String(n)}`;
    if (!taken.has(key)) {
      return key;
    }
  }
}

export function reaches(edges: readonly EditorEdge[], from: string, to: string): boolean {
  const children = new Map<string, string[]>();
  for (const edge of edges) {
    children.set(edge.parent, [...(children.get(edge.parent) ?? []), edge.child]);
  }
  const seen = new Set<string>();
  const stack = [from];
  while (stack.length > 0) {
    const current = stack.pop() ?? '';
    if (current === to) {
      return true;
    }
    if (!seen.has(current)) {
      seen.add(current);
      stack.push(...(children.get(current) ?? []));
    }
  }
  return false;
}

export type EdgeProblem = 'self' | 'duplicate' | 'cycle';

export function edgeProblem(
  edges: readonly EditorEdge[],
  parent: string,
  child: string,
): EdgeProblem | null {
  if (parent === child) {
    return 'self';
  }
  if (edges.some((edge) => edge.parent === parent && edge.child === child)) {
    return 'duplicate';
  }
  return reaches(edges, child, parent) ? 'cycle' : null;
}

export function fromVersion(injector: Injector, version: TemplateVersion | null): EditorGraph {
  if (version === null) {
    return { tasks: [newTask(injector, { key: 'task-1', position: { x: 16, y: 16 } })], edges: [] };
  }
  const placed = version.definition.tasks.map((task, index) => ({
    task,
    position: version.layout[task.key] ?? { x: 16 + index * (NODE_WIDTH + NEW_TASK_GAP), y: 16 },
  }));
  const tasks = placed.map(({ task, position }) =>
    newTask(injector, {
      key: task.key,
      rule: task.triggerRule ?? 'all_success',
      parentOutputs: task.parentOutputs ?? 'all',
      position,
      draft: draftOf(task),
    }),
  );
  const idByKey = new Map(tasks.map((task) => [task.key(), task.id]));
  const edges = version.definition.tasks.flatMap((task) =>
    (task.dependsOn ?? []).flatMap((parent) => {
      const parentId = idByKey.get(parent);
      const childId = idByKey.get(task.key);
      return parentId === undefined || childId === undefined
        ? []
        : [{ parent: parentId, child: childId }];
    }),
  );
  return { tasks, edges };
}

function draftOf(task: TemplateTask): JobSpecDraft {
  const spec = specFromRequest({
    command: task.command,
    timeoutSeconds: task.timeoutSeconds,
    memoryMiB: task.memoryMiB ?? null,
    cpuMillis: task.cpuMillis ?? null,
    holdMinutes: task.holdMinutes ?? null,
    priority: task.priority ?? null,
    retry: task.retry ?? null,
    name: task.name ?? null,
    description: task.description ?? null,
    tags: task.tags ?? null,
    inputs: task.inputs ?? null,
    outputs: task.outputs ?? null,
    params: task.params ?? null,
  });
  return { ...specToDraft(spec), priority: spec.priority };
}

export function toDefinition(
  graph: EditorGraph,
  priority: JobPriority = 'normal',
): TemplateVersion['definition'] {
  const keyById = new Map(graph.tasks.map((task) => [task.id, task.key().trim()]));
  return {
    ...(priority === 'normal' ? {} : { priority }),
    tasks: graph.tasks.map((task) => {
      const job = withoutStartAt(toSubmitRequest(draftToSpec(task.draft())));
      const dependsOn = graph.edges
        .filter((edge) => edge.child === task.id)
        .map((edge) => keyById.get(edge.parent) ?? '');
      const parentOutputs = task.parentOutputs();
      const rule = task.rule();
      return {
        key: task.key().trim(),
        ...job,
        ...(dependsOn.length === 0 ? {} : { dependsOn }),
        ...(rule === 'all_success' ? {} : { triggerRule: rule }),
        ...(parentOutputs === 'all'
          ? {}
          : {
              parentOutputs: typeof parentOutputs === 'string' ? parentOutputs : [...parentOutputs],
            }),
      };
    }),
  };
}

function withoutStartAt(
  request: ReturnType<typeof toSubmitRequest>,
): Omit<ReturnType<typeof toSubmitRequest>, 'startAt'> {
  const copy: Partial<ReturnType<typeof toSubmitRequest>> = { ...request };
  delete copy.startAt;
  return copy as Omit<ReturnType<typeof toSubmitRequest>, 'startAt'>;
}

export function toLayout(graph: EditorGraph): Record<string, NodePosition> {
  return Object.fromEntries(graph.tasks.map((task) => [task.key().trim(), task.position()]));
}

export function paramsFromVersion(params: readonly TemplateParam[]): EditorParam[] {
  return params.map((param) => ({
    id: localId('param'),
    name: param.name,
    description: param.description ?? '',
    value: param.default ?? '',
    required: param.required === true,
  }));
}

export function toParams(params: readonly EditorParam[]): TemplateParam[] {
  return params.map((param) => ({
    name: param.name.trim(),
    ...(param.description.trim() === '' ? {} : { description: param.description.trim() }),
    ...(param.required ? { required: true } : param.value === '' ? {} : { default: param.value }),
  }));
}

export function keyProblem(
  tasks: readonly EditorTask[],
  task: EditorTask,
): 'pattern' | 'duplicate' | null {
  const key = task.key().trim();
  if (!TASK_KEY_PATTERN.test(key)) {
    return 'pattern';
  }
  return tasks.some((other) => other !== task && other.key().trim() === key) ? 'duplicate' : null;
}

export function center(position: NodePosition): NodePosition {
  return { x: position.x + NODE_WIDTH / 2, y: position.y + NODE_HEIGHT / 2 };
}
