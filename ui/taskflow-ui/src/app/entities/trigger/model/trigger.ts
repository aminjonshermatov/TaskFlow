import type { TriggerFireHttpResponse } from '@core/api/generated/models/trigger-fire-http-response';
import type { TriggerHttpResponse } from '@core/api/generated/models/trigger-http-response';

export type Trigger = TriggerHttpResponse;
export type TriggerFire = TriggerFireHttpResponse;
export type TriggerKind = 'job' | 'run' | 'template';
export type TriggerOverlap = 'skip' | 'allow';
export type FireOutcome = 'created' | 'skipped_overlap' | 'failed';

export const DEFAULT_TIME_ZONE = 'UTC';

export function fireOutcome(fire: Pick<TriggerFire, 'outcome'>): FireOutcome {
  return fire.outcome === 'created' || fire.outcome === 'skipped_overlap' ? fire.outcome : 'failed';
}

export function sameTrigger(a: Trigger, b: Trigger): boolean {
  return (
    a.id === b.id &&
    a.updatedAt === b.updatedAt &&
    a.paused === b.paused &&
    a.nextFireAt === b.nextFireAt &&
    a.lastJobId === b.lastJobId &&
    a.lastRunId === b.lastRunId
  );
}

export function keepTrigger(previous: Trigger | null, next: Trigger): Trigger {
  return previous !== null && sameTrigger(previous, next) ? previous : next;
}

export function reconcileTriggers(
  previous: readonly Trigger[],
  next: readonly Trigger[],
): readonly Trigger[] {
  const byId = new Map(previous.map((trigger) => [trigger.id, trigger]));
  let changed = previous.length !== next.length;
  const reconciled = next.map((trigger, index) => {
    const kept = keepTrigger(byId.get(trigger.id) ?? null, trigger);
    if (kept !== previous[index]) {
      changed = true;
    }
    return kept;
  });
  return changed ? reconciled : previous;
}

export function browserTimeZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone || DEFAULT_TIME_ZONE;
}

export function knownTimeZones(): readonly string[] {
  const zones =
    typeof Intl.supportedValuesOf === 'function' ? Intl.supportedValuesOf('timeZone') : [];
  return zones.includes(DEFAULT_TIME_ZONE) ? zones : [DEFAULT_TIME_ZONE, ...zones];
}
