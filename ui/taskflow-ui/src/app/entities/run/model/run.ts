import type { RunHttpResponse } from '@core/api/generated/models/run-http-response';
import type { RunSummaryHttpResponse } from '@core/api/generated/models/run-summary-http-response';
import type { RunTaskHttpResponse } from '@core/api/generated/models/run-task-http-response';
import type { RunUpdate } from '@entities/job/data/job-events';
import {
  type JobProgress,
  type JobUpdate,
  isAhead,
  isNotBehind,
  progressOfUpdate,
} from '@entities/job/model/job';

export type Run = RunHttpResponse;
export type RunSummary = RunSummaryHttpResponse;
export type RunTask = RunTaskHttpResponse;
export type RunStatus = Run['status'];

export function isRunFinished(status: RunStatus): boolean {
  return status !== 'running';
}

function progressOfTask(task: RunTask): JobProgress {
  return { status: task.status, attempt: task.currentAttempt };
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
  const keepOutcome = isRunFinished(current.status) && !isRunFinished(fetched.status);
  return keepOutcome
    ? { ...fetched, status: current.status, finishedAt: current.finishedAt, tasks }
    : { ...fetched, tasks };
}

export function taskNames(run: Run | null): ReadonlyMap<string, string> {
  return new Map((run?.tasks ?? []).map((task) => [task.jobId, task.name ?? task.key]));
}

export function sameNames(a: ReadonlyMap<string, string>, b: ReadonlyMap<string, string>): boolean {
  return a.size === b.size && [...a].every(([jobId, name]) => b.get(jobId) === name);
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
    return { ...task, status: update.status, currentAttempt: update.attempt };
  });
  return tasks.some((task, index) => task !== run.tasks[index]) ? { ...run, tasks } : run;
}

export function applyRunUpdates(run: Run, updates: readonly RunUpdate[]): Run {
  const mine = updates.filter((update) => update.runId === run.id);
  const last = mine.at(-1);
  if (last === undefined || isRunFinished(run.status) || last.status === run.status) {
    return run;
  }
  return { ...run, status: last.status };
}
