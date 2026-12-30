import type { WorkerHttpResponse } from '@core/api/generated/models/worker-http-response';
import { coresOf } from './job-spec';

export interface LimitRange {
  readonly min: number;
  readonly max: number;
}

export interface LimitBounds {
  readonly byDefault: LimitRange;
  readonly ceiling: LimitRange;
}

export interface WorkerLimits {
  readonly memoryMiB: LimitBounds;
  readonly cpuCores: LimitBounds;
}

export type CeilingExcess = 'none' | 'some-workers' | 'all-workers';

function rangeOf(values: readonly number[]): LimitRange {
  return { min: Math.min(...values), max: Math.max(...values) };
}

export function summarizeLimits(workers: readonly WorkerHttpResponse[]): WorkerLimits | null {
  const limits = workers.map((worker) => worker.limits).filter((value) => value !== null);
  if (limits.length === 0) {
    return null;
  }
  return {
    memoryMiB: {
      byDefault: rangeOf(limits.map((value) => value.defaultMemoryMiB)),
      ceiling: rangeOf(limits.map((value) => value.maxMemoryMiB)),
    },
    cpuCores: {
      byDefault: rangeOf(limits.map((value) => coresOf(value.defaultCpuMillis))),
      ceiling: rangeOf(limits.map((value) => coresOf(value.maxCpuMillis))),
    },
  };
}

function sameRange(a: LimitRange, b: LimitRange): boolean {
  return a.min === b.min && a.max === b.max;
}

function sameBounds(a: LimitBounds, b: LimitBounds): boolean {
  return sameRange(a.byDefault, b.byDefault) && sameRange(a.ceiling, b.ceiling);
}

export function sameLimits(a: WorkerLimits | null, b: WorkerLimits | null): boolean {
  if (a === null || b === null) {
    return a === b;
  }
  return sameBounds(a.memoryMiB, b.memoryMiB) && sameBounds(a.cpuCores, b.cpuCores);
}

export function excessOf(value: number | null, ceiling: LimitRange): CeilingExcess {
  if (value === null || value <= ceiling.min) {
    return 'none';
  }
  return value > ceiling.max ? 'all-workers' : 'some-workers';
}

export function formatRange(range: LimitRange, format: (value: number) => string): string {
  return range.min === range.max ? format(range.min) : `${format(range.min)}–${format(range.max)}`;
}
