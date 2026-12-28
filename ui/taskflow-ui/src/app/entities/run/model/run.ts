import type { RunHttpResponse } from '@core/api/generated/models/run-http-response';
import type { RunSummaryHttpResponse } from '@core/api/generated/models/run-summary-http-response';
import type { RunTaskHttpResponse } from '@core/api/generated/models/run-task-http-response';
import type { RunUpdate } from '@entities/job/data/job-events';
import {
  type JobProgress,
  type JobUpdate,
  isAhead,
  isNotBehind,
  isTerminal,
  progressOfUpdate,
} from '@entities/job/model/job';

export type Run = RunHttpResponse;
export type RunSummary = RunSummaryHttpResponse;
export type RunTask = RunTaskHttpResponse;
export type RunStatus = Run['status'];
export type TriggerRule = RunTask['triggerRule'];

export interface TaskLinks {
  readonly task: RunTask;
  readonly parents: readonly RunTask[];
  readonly children: readonly RunTask[];
}

export type TaskReason =
  | { readonly kind: 'root' }
  | { readonly kind: 'waiting'; readonly on: readonly RunTask[] }
  | { readonly kind: 'skipped'; readonly because: readonly RunTask[] }
  | { readonly kind: 'started' };

export function isRunFinished(status: RunStatus): boolean {
  return status !== 'running';
}

function progressOfTask(task: RunTask): JobProgress {
  return { status: task.status, attempt: task.currentAttempt, reopens: task.reopens };
}

function reopenedAfter(before: readonly RunTask[], after: readonly RunTask[]): boolean {
  const known = new Map(before.map((task) => [task.jobId, task.reopens]));
  return after.some(
    (task) => !isTerminal(task.status) && task.reopens > (known.get(task.jobId) ?? task.reopens),
  );
}

export function mergeRun(current: Run | null, fetched: Run): Run {
  if (current?.id !== fetched.id) {
    return fetched;
  }
  const known = new Map(current.tasks.map((task) => [task.jobId, task]));
  const tasks = fetched.tasks.map((task) => {
    const mine = known.get(task.jobId);
    return mine === undefined || isNotBehind(progressOfTask(task), progressOfTask(mine))
      ? task
      : mine;
  });
  const keepStatus =
    reopenedAfter(fetched.tasks, current.tasks) ||
    (isRunFinished(current.status) &&
      !isRunFinished(fetched.status) &&
      !reopenedAfter(current.tasks, fetched.tasks));
  return keepStatus
    ? { ...fetched, status: current.status, finishedAt: current.finishedAt, tasks }
    : { ...fetched, tasks };
}

export function taskNames(run: Run | null): ReadonlyMap<string, string> {
  return new Map((run?.tasks ?? []).map((task) => [task.jobId, task.name ?? task.key]));
}

export function taskRules(run: Run | null): ReadonlyMap<string, TriggerRule> {
  return new Map((run?.tasks ?? []).map((task) => [task.jobId, task.triggerRule]));
}

export function sameMaps<V>(a: ReadonlyMap<string, V>, b: ReadonlyMap<string, V>): boolean {
  return a.size === b.size && [...a].every(([key, value]) => b.get(key) === value);
}

export function applyTaskUpdates(run: Run, updates: readonly JobUpdate[]): Run {
  const latest = new Map<string, JobUpdate>();
  for (const update of updates) {
    if (update.runId === run.id) {
      latest.set(update.jobId, update);
    }
  }
  if (latest.size === 0) {
    return run;
  }
  const tasks = run.tasks.map((task) => {
    const update = latest.get(task.jobId);
    if (update === undefined || !isAhead(progressOfUpdate(update), progressOfTask(task))) {
      return task;
    }
    return {
      ...task,
      status: update.status,
      currentAttempt: update.attempt,
      reopens: update.reopens,
    };
  });
  if (tasks.every((task, index) => task === run.tasks[index])) {
    return run;
  }
  return isRunFinished(run.status) && reopenedAfter(run.tasks, tasks)
    ? { ...run, status: 'running', finishedAt: null, tasks }
    : { ...run, tasks };
}

export function applyRunUpdates(run: Run, updates: readonly RunUpdate[]): Run {
  const mine = updates.filter((update) => update.runId === run.id);
  const last = mine.at(-1);
  if (last === undefined || isRunFinished(run.status) || last.status === run.status) {
    return run;
  }
  return { ...run, status: last.status };
}

export function taskLinks(run: Run, jobId: string): TaskLinks | null {
  const task = run.tasks.find((candidate) => candidate.jobId === jobId);
  if (task === undefined) {
    return null;
  }
  const byKey = new Map(run.tasks.map((candidate) => [candidate.key, candidate]));
  const parents: RunTask[] = [];
  const children: RunTask[] = [];
  for (const [parent, child] of run.edges) {
    if (child === task.key && parent !== undefined) {
      const found = byKey.get(parent);
      if (found !== undefined) {
        parents.push(found);
      }
    }
    if (parent === task.key && child !== undefined) {
      const found = byKey.get(child);
      if (found !== undefined) {
        children.push(found);
      }
    }
  }
  return { task, parents, children };
}

export function taskReason({ task, parents }: TaskLinks): TaskReason {
  if (parents.length === 0) {
    return { kind: 'root' };
  }
  if (task.status === 'blocked') {
    return { kind: 'waiting', on: parents.filter((parent) => !isTerminal(parent.status)) };
  }
  if (task.status === 'upstream_failed') {
    const because =
      task.triggerRule === 'all_success'
        ? parents.filter((parent) => isTerminal(parent.status) && parent.status !== 'succeeded')
        : parents;
    return { kind: 'skipped', because };
  }
  return { kind: 'started' };
}
