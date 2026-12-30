import { Injectable, type Injector } from '@angular/core';
import type { JobSpecDraft } from '@entities/job/model/job-spec';
import { NAME_MAX_LENGTH } from '@entities/job/model/job-tags';
import type { TriggerRule } from '@entities/run/model/run';
import type { NodePosition } from '@entities/template/model/template';
import {
  type EditorEdge,
  type EditorGraph,
  type EditorTask,
  NEW_TASK_GAP,
  type ParentOutputs,
  TASK_KEY_MAX,
  newTask,
} from './editor-model';

interface CopiedTask {
  readonly id: string;
  readonly key: string;
  readonly rule: TriggerRule;
  readonly parentOutputs: ParentOutputs;
  readonly position: NodePosition;
  readonly draft: JobSpecDraft;
}

export interface CopiedTasks {
  readonly tasks: readonly CopiedTask[];
  readonly parents: readonly EditorEdge[];
  readonly keys: ReadonlyMap<string, string>;
}

const KEY_SUFFIX = '-copy';
const COPIED_KEY = /-copy(-\d+)?$/;

export function copyTasks(graph: EditorGraph, ids: readonly string[]): CopiedTasks {
  const selected = new Set(ids);
  return {
    tasks: graph.tasks
      .filter((task) => selected.has(task.id))
      .map((task) => ({
        id: task.id,
        key: task.key().trim(),
        rule: task.rule(),
        parentOutputs: task.parentOutputs(),
        position: task.position(),
        draft: structuredClone(task.draft()),
      })),
    parents: graph.edges.filter((edge) => selected.has(edge.child)),
    keys: new Map(graph.tasks.map((task) => [task.id, task.key().trim()])),
  };
}

export function copiedKey(key: string, taken: ReadonlySet<string>): string {
  const base = key.replace(COPIED_KEY, '');
  for (let n = 1; ; n++) {
    const suffix = n === 1 ? KEY_SUFFIX : `${KEY_SUFFIX}-${String(n)}`;
    const candidate = base.slice(0, TASK_KEY_MAX - suffix.length) + suffix;
    if (!taken.has(candidate)) {
      return candidate;
    }
  }
}

export function copiedName(name: string, suffix: string): string {
  const trimmed = name.trim();
  return trimmed === '' || trimmed.endsWith(suffix)
    ? trimmed
    : trimmed.slice(0, NAME_MAX_LENGTH - suffix.length) + suffix;
}

export function pasteTasks(
  injector: Injector,
  graph: EditorGraph,
  copied: CopiedTasks,
  options: { readonly nameSuffix: string; readonly offset: number },
): EditorGraph {
  const taken = new Set(graph.tasks.map((task) => task.key().trim()));
  const pastedKeys = new Map<string, string>();
  for (const task of copied.tasks) {
    const key = copiedKey(task.key, taken);
    taken.add(key);
    pastedKeys.set(task.id, key);
  }

  const present = new Map(graph.tasks.map((task) => [task.id, task.key().trim()]));
  const parentsOf = (id: string): string[] =>
    copied.parents
      .filter((edge) => edge.child === id)
      .map((edge) => edge.parent)
      .filter((parent) => pastedKeys.has(parent) || present.has(parent));
  const outputsOf = (task: CopiedTask): ParentOutputs => {
    if (typeof task.parentOutputs === 'string') {
      return task.parentOutputs;
    }
    const listed = new Set(task.parentOutputs);
    const kept = parentsOf(task.id)
      .filter((parent) => listed.has(copied.keys.get(parent) ?? ''))
      .map((parent) => pastedKeys.get(parent) ?? present.get(parent) ?? '');
    return kept.length === 0 ? 'none' : kept;
  };

  const pasted = new Map<string, EditorTask>(
    copied.tasks.map((task) => {
      const draft = structuredClone(task.draft);
      return [
        task.id,
        newTask(injector, {
          key: pastedKeys.get(task.id) ?? '',
          rule: task.rule,
          parentOutputs: outputsOf(task),
          position: {
            x: task.position.x + options.offset,
            y: task.position.y + options.offset,
          },
          draft: { ...draft, name: copiedName(draft.name, options.nameSuffix) },
        }),
      ];
    }),
  );
  return {
    tasks: [...pasted.values()],
    edges: [...pasted].flatMap(([id, task]) =>
      parentsOf(id).map((parent) => ({ parent: pasted.get(parent)?.id ?? parent, child: task.id })),
    ),
  };
}

@Injectable({ providedIn: 'root' })
export class TaskClipboard {
  private copied: CopiedTasks | null = null;
  private pastes = 0;

  copy(graph: EditorGraph, ids: readonly string[]): void {
    this.copied = copyTasks(graph, ids);
    this.pastes = 0;
  }

  paste(injector: Injector, graph: EditorGraph, nameSuffix: string): EditorGraph | null {
    if (this.copied === null) {
      return null;
    }
    this.pastes += 1;
    return pasteTasks(injector, graph, this.copied, {
      nameSuffix,
      offset: (this.pastes * NEW_TASK_GAP) / 2,
    });
  }
}
