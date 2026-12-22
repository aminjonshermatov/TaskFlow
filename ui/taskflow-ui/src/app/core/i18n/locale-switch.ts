import { Component, DOCUMENT, InjectionToken, LOCALE_ID, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatAnchor } from '@angular/material/button';
import { NavigationEnd, Router } from '@angular/router';
import { filter, map } from 'rxjs';

export const LOCALE_NAMES = { ru: 'Русский', en: 'English' } as const;
export type AppLocale = keyof typeof LOCALE_NAMES;
export const APP_LOCALES = Object.keys(LOCALE_NAMES) as AppLocale[];
export const LOCALE_COOKIE = 'tf-locale';
const COOKIE_MAX_AGE_S = 365 * 24 * 60 * 60;

export interface LocaleSite {
  readonly root: string;
  readonly current: AppLocale;
}

export function localeSite(baseUri: string, localeId: string): LocaleSite | null {
  const path = new URL(baseUri).pathname;
  const current = APP_LOCALES.find(
    (locale) => localeId === locale || localeId.startsWith(`${locale}-`),
  );
  if (current === undefined || !path.endsWith(`/${current}/`)) {
    return null;
  }
  return { root: path.slice(0, path.length - current.length - 1), current };
}

export const LOCALE_SITE = new InjectionToken<LocaleSite | null>('LOCALE_SITE', {
  providedIn: 'root',
  factory: () => localeSite(inject(DOCUMENT).baseURI, inject(LOCALE_ID)),
});

@Component({
  selector: 'tf-locale-switch',
  imports: [MatAnchor],
  template: `
    @if (target(); as target) {
      <a
        matButton
        class="tf-locale-switch"
        [href]="target.href"
        [attr.hreflang]="target.locale"
        [attr.lang]="target.locale"
        [attr.aria-label]="target.label"
        [attr.data-locale]="target.locale"
        (click)="remember(target.locale)"
        (auxclick)="remember(target.locale)"
        >{{ target.code }}</a
      >
    }
  `,
})
export class LocaleSwitch {
  private readonly site = inject(LOCALE_SITE);
  private readonly document = inject(DOCUMENT);
  private readonly router = inject(Router);
  private readonly url = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );

  protected readonly target = computed(() => {
    const site = this.site;
    const locale = APP_LOCALES.find((candidate) => candidate !== site?.current);
    if (site === null || locale === undefined) {
      return null;
    }
    const code = locale.toUpperCase();
    return {
      locale,
      code,
      label: `${code} — ${LOCALE_NAMES[locale]}`,
      href: `${site.root}${locale}${this.url()}`,
    };
  });

  protected remember(locale: AppLocale): void {
    this.document.cookie = `${LOCALE_COOKIE}=${locale}; path=/; max-age=${String(COOKIE_MAX_AGE_S)}; samesite=lax`;
  }
}
