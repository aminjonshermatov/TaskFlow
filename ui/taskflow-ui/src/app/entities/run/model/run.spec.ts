import {
  taskLinks,
  taskReason,
  applyRunUpdates,
  applyTaskUpdates,
  mergeRun,
  sameMaps,
  taskNames,
  type Run,
} from './run';

function run(overrides: Partial<Run> = {}): Run {
  return {
    id: 'run-1',
    name: 'nightly',
    status: 'running',
    createdAt: '2026-12-28T10:00:00Z',
    finishedAt: null,
    priority: 'normal',
    tasks: [
      {
        jobId: 'a',
        key: 'fetch',
        name: 'fetch',
        status: 'running',
        triggerRule: 'all_success',
        currentAttempt: 1,
        reopens: 0,
        outputs: [],
      },
      {
        jobId: 'b',
        key: 'build',
        name: 'build',
        status: 'blocked',
        triggerRule: 'all_success',
        currentAttempt: 0,
        reopens: 0,
        outputs: [],
      },
    ],
    edges: [['fetch', 'build']],
    ...overrides,
  };
}

describe('run model', () => {
  it('applies the latest update of each task of this run only', () => {
    const before = run();

    const after = applyTaskUpdates(before, [
      { jobId: 'a', status: 'succeeded', attempt: 1, runId: 'run-1', reopens: 0 },
      { jobId: 'b', status: 'scheduled', attempt: 0, runId: 'run-1', reopens: 0 },
      { jobId: 'b', status: 'queued', attempt: 1, runId: 'run-1', reopens: 0 },
      { jobId: 'a', status: 'failed', attempt: 1, runId: 'other-run', reopens: 0 },
    ]);

    expect(after.tasks.map((task) => [task.status, task.currentAttempt])).toEqual([
      ['succeeded', 1],
      ['queued', 1],
    ]);
    expect(after.tasks[0]).not.toBe(before.tasks[0]);
  });

  it('keeps the same objects when no update moves a task forward', () => {
    const before = run();

    const after = applyTaskUpdates(before, [
      { jobId: 'a', status: 'queued', attempt: 1, runId: 'run-1', reopens: 0 },
      { jobId: 'x', status: 'running', attempt: 1, runId: 'other-run', reopens: 0 },
    ]);

    expect(after).toBe(before);
  });

  it('moves a running run to its final status once and then ignores updates', () => {
    const before = run();

    const failed = applyRunUpdates(before, [{ runId: 'run-1', status: 'failed' }]);
    const again = applyRunUpdates(failed, [{ runId: 'run-1', status: 'canceled' }]);

    expect(failed.status).toBe('failed');
    expect(again).toBe(failed);
    expect(applyRunUpdates(before, [{ runId: 'other', status: 'failed' }])).toBe(before);
  });

  it('reopens a failed run when one of its tasks is retried, whatever comes first', () => {
    const failed = run({
      status: 'failed',
      finishedAt: '2026-12-28T10:05:00Z',
      tasks: run().tasks.map((task) => ({ ...task, status: 'failed', currentAttempt: 1 })),
    });
    const retried = {
      jobId: 'a',
      status: 'retrying',
      attempt: 1,
      runId: 'run-1',
      reopens: 1,
    } as const;

    const reopened = applyTaskUpdates(failed, [retried]);

    expect(reopened).toMatchObject({ status: 'running', finishedAt: null });
    expect(reopened.tasks[0]).toMatchObject({ status: 'retrying', reopens: 1 });
    expect(applyRunUpdates(failed, [{ runId: 'run-1', status: 'running' }])).toBe(failed);
    expect(mergeRun(failed, { ...failed, status: 'running', finishedAt: null })).toMatchObject({
      status: 'failed',
    });
    const fetched = {
      ...failed,
      status: 'running' as const,
      finishedAt: null,
      tasks: reopened.tasks,
    };
    expect(mergeRun(failed, fetched)).toMatchObject({ status: 'running', finishedAt: null });
    expect(mergeRun(reopened, failed)).toMatchObject({ status: 'running', finishedAt: null });
  });

  it('keeps what events already moved past when an older snapshot arrives', () => {
    const current = applyRunUpdates(
      applyTaskUpdates(run(), [
        { jobId: 'a', status: 'succeeded', attempt: 1, runId: 'run-1', reopens: 0 },
      ]),
      [{ runId: 'run-1', status: 'succeeded' }],
    );
    const stale = run();
    const merged = mergeRun(current, stale);

    expect(merged.tasks.map((task) => task.status)).toEqual(['succeeded', 'blocked']);
    expect(merged.status).toBe('succeeded');

    const fresh = run({
      status: 'succeeded',
      finishedAt: '2026-12-28T10:05:00Z',
      tasks: stale.tasks.map((task) => ({ ...task, status: 'succeeded', currentAttempt: 1 })),
    });
    expect(mergeRun(current, fresh)).toEqual(fresh);
    expect(mergeRun(null, stale)).toBe(stale);
    expect(mergeRun(run({ id: 'other' }), stale)).toBe(stale);
  });

  it('names tasks by name or key and compares names by value', () => {
    const names = taskNames(run({ tasks: run().tasks.map((task) => ({ ...task, name: null })) }));

    expect([...names]).toEqual([
      ['a', 'fetch'],
      ['b', 'build'],
    ]);
    expect(sameMaps(names, taskNames(run()))).toBe(true);
    expect(sameMaps(names, new Map([['a', 'fetch']]))).toBe(false);
  });

  it('links a task to its parents and children and explains why it waits or was skipped', () => {
    const task = (
      jobId: string,
      key: string,
      status: Run['tasks'][number]['status'],
      triggerRule: Run['tasks'][number]['triggerRule'] = 'all_success',
    ) => ({
      jobId,
      key,
      name: null,
      status,
      triggerRule,
      currentAttempt: 0,
      reopens: 0,
      outputs: [],
    });
    const graph = run({
      tasks: [
        task('a', 'fetch', 'failed'),
        task('b', 'lint', 'running'),
        task('c', 'deploy', 'upstream_failed'),
        task('d', 'report', 'blocked', 'all_done'),
        task('e', 'notify', 'upstream_failed', 'any_success'),
      ],
      edges: [
        ['fetch', 'deploy'],
        ['lint', 'deploy'],
        ['fetch', 'report'],
        ['lint', 'report'],
        ['fetch', 'notify'],
      ],
    });
    const links = (jobId: string) => {
      const found = taskLinks(graph, jobId);
      if (found === null) {
        throw new Error(jobId);
      }
      return found;
    };
    const ids = (reason: ReturnType<typeof taskReason>) =>
      (reason.kind === 'waiting' ? reason.on : reason.kind === 'skipped' ? reason.because : []).map(
        (parent) => parent.jobId,
      );

    expect(links('a').children.map((child) => child.jobId)).toEqual(['c', 'd', 'e']);
    expect(links('c').parents.map((parent) => parent.jobId)).toEqual(['a', 'b']);
    expect(taskLinks(graph, 'missing')).toBeNull();

    expect(taskReason(links('a'))).toEqual({ kind: 'root' });
    expect(taskReason(links('d')).kind).toBe('waiting');
    expect(ids(taskReason(links('d')))).toEqual(['b']);
    expect(taskReason(links('c')).kind).toBe('skipped');
    expect(ids(taskReason(links('c')))).toEqual(['a']);
    expect(ids(taskReason(links('e')))).toEqual(['a']);
    expect(taskReason({ ...links('b'), parents: [links('a').task] })).toEqual({ kind: 'started' });
  });
});
