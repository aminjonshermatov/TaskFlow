import { DOCUMENT, InjectionToken, inject } from '@angular/core';

export const REVOKE_URL_AFTER_MS = 60_000;

export type SaveFile = (blob: Blob, name: string) => void;

export const SAVE_FILE = new InjectionToken<SaveFile>('SAVE_FILE', {
  providedIn: 'root',
  factory: () => {
    const document = inject(DOCUMENT);
    return (blob, name) => {
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = name;
      link.click();
      setTimeout(() => {
        URL.revokeObjectURL(url);
      }, REVOKE_URL_AFTER_MS);
    };
  },
});
