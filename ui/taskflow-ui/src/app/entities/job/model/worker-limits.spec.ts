import type { WorkerHttpResponse } from '@core/api/generated/models/worker-http-response';
import { excessOf, formatRange, summarizeLimits } from './worker-limits';

function worker(limits: WorkerHttpResponse['limits']): WorkerHttpResponse {
  return {
    id: 'w',
    host: 'w',
    slots: 4,
    runningJobIds: [],
    limits,
    lastSeenAt: '2026-12-22T10:00:00Z',
  };
}

const SMALL = {
  defaultMemoryMiB: 512,
  maxMemoryMiB: 4096,
  defaultCpuMillis: 500,
  maxCpuMillis: 4000,
};
const LARGE = {
  defaultMemoryMiB: 1024,
  maxMemoryMiB: 8192,
  defaultCpuMillis: 1000,
  maxCpuMillis: 4000,
};

describe('worker limits', () => {
  it('spans the workers that report limits and ignores the ones that do not', () => {
    expect(summarizeLimits([worker(LARGE), worker(null), worker(SMALL)])).toEqual({
      memoryMiB: { byDefault: { min: 512, max: 1024 }, ceiling: { min: 4096, max: 8192 } },
      cpuCores: { byDefault: { min: 0.5, max: 1 }, ceiling: { min: 4, max: 4 } },
    });
  });

  it('knows nothing when no worker reports limits', () => {
    expect(summarizeLimits([])).toBeNull();
    expect(summarizeLimits([worker(null)])).toBeNull();
  });

  it.each([
    [null, 'none'],
    [4096, 'none'],
    [4097, 'some-workers'],
    [8192, 'some-workers'],
    [8193, 'all-workers'],
  ] as const)('compares %s with ceilings from 4096 to 8192: %s', (value, expected) => {
    expect(excessOf(value, { min: 4096, max: 8192 })).toBe(expected);
  });

  it('formats equal bounds as one number', () => {
    expect(formatRange({ min: 4, max: 4 }, String)).toBe('4');
    expect(formatRange({ min: 1, max: 4 }, String)).toBe('1–4');
  });
});
