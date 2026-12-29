import type { TriggerFireHttpResponse } from '@core/api/generated/models/trigger-fire-http-response';
import type { TriggerHttpResponse } from '@core/api/generated/models/trigger-http-response';

export type Trigger = TriggerHttpResponse;
export type TriggerFire = TriggerFireHttpResponse;
export type TriggerKind = 'job' | 'run';
export type TriggerOverlap = 'skip' | 'allow';
export type FireOutcome = 'created' | 'skipped_overlap' | 'failed';

export const DEFAULT_TIME_ZONE = 'UTC';

export function triggerKind(trigger: Pick<Trigger, 'kind'>): TriggerKind {
  return trigger.kind === 'run' ? 'run' : 'job';
}

export function fireOutcome(fire: Pick<TriggerFire, 'outcome'>): FireOutcome {
  return fire.outcome === 'created' || fire.outcome === 'skipped_overlap' ? fire.outcome : 'failed';
}

export function browserTimeZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone || DEFAULT_TIME_ZONE;
}

export function knownTimeZones(): readonly string[] {
  const zones =
    typeof Intl.supportedValuesOf === 'function' ? Intl.supportedValuesOf('timeZone') : [];
  return zones.includes(DEFAULT_TIME_ZONE) ? zones : [DEFAULT_TIME_ZONE, ...zones];
}
