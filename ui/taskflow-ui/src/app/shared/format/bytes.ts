import { InjectionToken, LOCALE_ID, inject } from '@angular/core';

export type FormatBytes = (bytes: number) => string;

const UNITS = ['byte', 'kilobyte', 'megabyte', 'gigabyte', 'terabyte'] as const;
const STEP = 1000;

export function bytesFormatter(locale: string): FormatBytes {
  const formats = UNITS.map(
    (unit) =>
      new Intl.NumberFormat(locale, {
        style: 'unit',
        unit,
        unitDisplay: unit === 'byte' ? 'narrow' : 'short',
        maximumFractionDigits: unit === 'byte' ? 0 : 1,
      }),
  );
  return (bytes) => {
    let value = Math.max(0, bytes);
    let index = 0;
    while (value >= STEP && index < UNITS.length - 1) {
      value /= STEP;
      index++;
    }
    return (formats[index] ?? formats[0])?.format(value) ?? String(bytes);
  };
}

export const FORMAT_BYTES = new InjectionToken<FormatBytes>('FORMAT_BYTES', {
  providedIn: 'root',
  factory: () => bytesFormatter(inject(LOCALE_ID)),
});
