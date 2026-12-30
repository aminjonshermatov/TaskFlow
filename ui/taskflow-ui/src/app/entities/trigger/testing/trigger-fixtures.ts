import type { Trigger, TriggerFire } from '../model/trigger';

export function triggerFixture(overrides: Partial<Trigger> = {}): Trigger {
  return {
    id: '0194f3a2-0000-7000-8000-00000000a001',
    name: 'nightly',
    cron: '0 3 * * *',
    timeZone: 'UTC',
    overlap: 'skip',
    paused: false,
    kind: 'job',
    job: { command: 'make', timeoutSeconds: 60 },
    run: null,
    template: null,
    nextFireAt: '2026-12-30T03:00:00Z',
    nextFires: ['2026-12-30T03:00:00Z', '2026-12-31T03:00:00Z'],
    lastJobId: null,
    lastRunId: null,
    createdAt: '2026-12-29T10:00:00Z',
    updatedAt: '2026-12-29T10:00:00Z',
    ...overrides,
  };
}

export function fireFixture(id: string, overrides: Partial<TriggerFire> = {}): TriggerFire {
  return {
    id,
    scheduledAt: '2026-12-29T03:00:00Z',
    firedAt: '2026-12-29T03:00:01Z',
    outcome: 'created',
    jobId: 'job-1',
    runId: null,
    missed: 0,
    error: null,
    ...overrides,
  };
}
