import { InjectionToken } from '@angular/core';

export type Confirm = (message: string) => boolean;

export const CONFIRM = new InjectionToken<Confirm>('CONFIRM', {
  providedIn: 'root',
  factory: () => (message) => window.confirm(message),
});
