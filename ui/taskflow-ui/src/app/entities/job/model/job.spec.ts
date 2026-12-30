import {
  type JobProgress,
  type JobStatus,
  isAhead,
  isNotBehind,
  isRetryable,
  isTerminal,
} from './job';

const at = (status: JobStatus, attempt: number, reopens = 0): JobProgress => ({
  status,
  attempt,
  reopens,
});

describe('job progress', () => {
  it.each<[JobProgress, JobProgress]>([
    [at('queued', 1), at('scheduled', 0)],
    [at('running', 1), at('queued', 1)],
    [at('succeeded', 1), at('queued', 1)],
    [at('retrying', 1), at('running', 1)],
    [at('queued', 2), at('retrying', 1)],
    [at('canceled', 0), at('scheduled', 0)],
    [at('canceled', 1), at('retrying', 1)],
    [at('scheduled', 0), at('blocked', 0)],
    [at('upstream_failed', 0), at('blocked', 0)],
    [at('canceled', 0), at('blocked', 0)],
    [at('retrying', 1, 1), at('failed', 1)],
    [at('blocked', 1, 1), at('succeeded', 1)],
    [at('scheduled', 1, 1), at('upstream_failed', 0)],
  ])('%j is ahead of %j', (next, current) => {
    expect(isAhead(next, current)).toBe(true);
  });

  it.each<[JobProgress, JobProgress]>([
    [at('queued', 1), at('running', 1)],
    [at('running', 1), at('retrying', 1)],
    [at('retrying', 1), at('queued', 2)],
    [at('running', 1), at('running', 1)],
    [at('running', 1), at('succeeded', 1)],
    [at('queued', 2), at('failed', 1)],
    [at('blocked', 0), at('scheduled', 0)],
    [at('scheduled', 0), at('upstream_failed', 0)],
    [at('failed', 1), at('retrying', 1, 1)],
    [at('succeeded', 3), at('blocked', 1, 1)],
  ])('%j is not ahead of %j', (next, current) => {
    expect(isAhead(next, current)).toBe(false);
  });

  it('accepts a snapshot of the same progress but not an older one', () => {
    expect(isNotBehind(at('running', 1), at('running', 1))).toBe(true);
    expect(isNotBehind(at('succeeded', 1), at('succeeded', 1))).toBe(true);
    expect(isNotBehind(at('queued', 1), at('running', 1))).toBe(false);
    expect(isNotBehind(at('running', 1), at('succeeded', 1))).toBe(false);
  });

  it('accepts a reopened snapshot after a terminal one and never an earlier round', () => {
    expect(isNotBehind(at('retrying', 1, 1), at('failed', 1))).toBe(true);
    expect(isNotBehind(at('failed', 1), at('queued', 2, 1))).toBe(false);
    expect(isNotBehind(at('failed', 2, 1), at('failed', 2, 1))).toBe(true);
  });

  it('retries only failed, timed out and lost jobs', () => {
    const retryable = (['failed', 'timed_out', 'out_of_memory', 'lost'] as const).every(
      isRetryable,
    );
    const others = (
      ['succeeded', 'canceled', 'upstream_failed', 'running', 'retrying', 'blocked'] as const
    ).some(isRetryable);

    expect(retryable).toBe(true);
    expect(others).toBe(false);
  });

  it('knows the terminal statuses', () => {
    const terminal = (
      [
        'succeeded',
        'failed',
        'timed_out',
        'out_of_memory',
        'lost',
        'canceled',
        'upstream_failed',
      ] as const
    ).every(isTerminal);
    const open = (['blocked', 'scheduled', 'queued', 'running', 'retrying'] as const).some(
      isTerminal,
    );

    expect(terminal).toBe(true);
    expect(open).toBe(false);
  });
});
