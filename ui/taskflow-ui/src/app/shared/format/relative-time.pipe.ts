import { LOCALE_ID, Pipe, type PipeTransform, inject } from '@angular/core';

const UNITS: readonly [Intl.RelativeTimeFormatUnit, number][] = [
  ['day', 86_400],
  ['hour', 3_600],
  ['minute', 60],
  ['second', 1],
];

export function formatRelativeTime(
  format: Intl.RelativeTimeFormat,
  timestamp: string,
  nowMs: number,
): string {
  const elapsedSeconds = Math.max(0, Math.round((nowMs - Date.parse(timestamp)) / 1_000));
  for (const [unit, seconds] of UNITS) {
    if (elapsedSeconds >= seconds || unit === 'second') {
      return format.format(-Math.floor(elapsedSeconds / seconds), unit);
    }
  }
  return format.format(0, 'second');
}

@Pipe({ name: 'relativeTime' })
export class RelativeTimePipe implements PipeTransform {
  private readonly format = new Intl.RelativeTimeFormat(inject(LOCALE_ID), { numeric: 'auto' });

  transform(timestamp: string, nowMs: number): string {
    return formatRelativeTime(this.format, timestamp, nowMs);
  }
}
