import { applyRunUpdates, applyTaskUpdates, mergeRun, sameNames, taskNames, type Run } from './run';

function run(overrides: Partial<Run> = {}): Run {
  return {
    id: 'run-1',
    name: 'nightly',
    status: 'running',
    createdAt: '2026-12-28T10:00:00Z',
    finishedAt: null,
    tasks: [
      {
        jobId: 'a',
        key: 'fetch',
        name: 'fetch',
        status: 'running',
        triggerRule: 'all_success',
        currentAttempt: 1,
      },
      {
        jobId: 'b',
        key: 'build',
        name: 'build',
        status: 'blocked',
        triggerRule: 'all_success',
        currentAttempt: 0,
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
      { jobId: 'a', status: 'succeeded', attempt: 1, runId: 'run-1' },
      { jobId: 'b', status: 'scheduled', attempt: 0, runId: 'run-1' },
      { jobId: 'b', status: 'queued', attempt: 1, runId: 'run-1' },
      { jobId: 'a', status: 'failed', attempt: 1, runId: 'other-run' },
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
      { jobId: 'a', status: 'queued', attempt: 1, runId: 'run-1' },
      { jobId: 'x', status: 'running', attempt: 1, runId: 'other-run' },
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

  it('keeps what events already moved past when an older snapshot arrives', () => {
    const current = applyRunUpdates(
      applyTaskUpdates(run(), [{ jobId: 'a', status: 'succeeded', attempt: 1, runId: 'run-1' }]),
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
    expect(sameNames(names, taskNames(run()))).toBe(true);
    expect(sameNames(names, new Map([['a', 'fetch']]))).toBe(false);
  });
});
