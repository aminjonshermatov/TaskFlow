import { InjectionToken, LOCALE_ID, inject } from '@angular/core';

export type FormatNumber = (value: number) => string;

export const FORMAT_NUMBER = new InjectionToken<FormatNumber>('FORMAT_NUMBER', {
  providedIn: 'root',
  factory: () => {
    const format = new Intl.NumberFormat(inject(LOCALE_ID));
    return (value) => format.format(value);
  },
});
