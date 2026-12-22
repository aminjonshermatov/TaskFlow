import { LOCALE_ID, Pipe, type PipeTransform, inject } from '@angular/core';

export const DATE_TIME_OPTIONS: Intl.DateTimeFormatOptions = {
  day: '2-digit',
  month: '2-digit',
  year: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
};

@Pipe({ name: 'dateTime' })
export class DateTimePipe implements PipeTransform {
  private readonly format = new Intl.DateTimeFormat(inject(LOCALE_ID), DATE_TIME_OPTIONS);

  transform(timestamp: string | null | undefined): string {
    return timestamp ? this.format.format(new Date(timestamp)) : '';
  }
}
