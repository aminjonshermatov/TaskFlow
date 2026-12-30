import { type Provider, type WritableSignal, signal } from '@angular/core';
import { WorkerLimitsSource } from '../data/worker-limits-source';
import type { WorkerLimits } from '../model/worker-limits';

export function provideWorkerLimitsStub(
  limits: WritableSignal<WorkerLimits | null> = signal(null),
): Provider {
  return { provide: WorkerLimitsSource, useValue: { limits, refresh: () => undefined } };
}
