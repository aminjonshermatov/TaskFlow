import { segmentsOf } from './run-task-bar';

describe('run task bar', () => {
  it('orders segments by status and sizes them by share', () => {
    expect(segmentsOf({ failed: 1, succeeded: 3, upstream_failed: 0 })).toEqual([
      { status: 'succeeded', count: 3, percent: 75 },
      { status: 'failed', count: 1, percent: 25 },
    ]);
    expect(segmentsOf({})).toEqual([]);
  });
});
