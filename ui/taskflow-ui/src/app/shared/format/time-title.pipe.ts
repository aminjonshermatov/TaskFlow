import { LOCALE_ID, Pipe, type PipeTransform, inject } from '@angular/core';

export const TIME_TITLE_OPTIONS: Intl.DateTimeFormatOptions = {
  day: 'numeric',
  month: 'long',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
  fractionalSecondDigits: 3,
  timeZoneName: 'longOffset',
};

export function formatTimeTitle(format: Intl.DateTimeFormat, timestamp: string): string {
  return `${format.format(new Date(timestamp))} (${format.resolvedOptions().timeZone})`;
}

@Pipe({ name: 'timeTitle' })
export class TimeTitlePipe implements PipeTransform {
  private readonly format = new Intl.DateTimeFormat(inject(LOCALE_ID), TIME_TITLE_OPTIONS);

  transform(timestamp: string | null | undefined): string {
    return timestamp ? formatTimeTitle(this.format, timestamp) : '';
  }
}
