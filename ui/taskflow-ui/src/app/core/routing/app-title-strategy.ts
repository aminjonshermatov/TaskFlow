import { DestroyRef, Injectable, effect, inject } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { type RouterStateSnapshot, TitleStrategy } from '@angular/router';

export const APP_TITLE = 'TaskFlow';

@Injectable()
export class AppTitleStrategy extends TitleStrategy {
  private readonly title = inject(Title);
  private routeTitle: string | undefined;
  private detail: string | null = null;

  override updateTitle(snapshot: RouterStateSnapshot): void {
    this.routeTitle = this.buildTitle(snapshot);
    this.render();
  }

  setDetail(detail: string | null): void {
    this.detail = detail;
    this.render();
  }

  private render(): void {
    const pageTitle = this.detail ?? this.routeTitle;
    this.title.setTitle(pageTitle === undefined ? APP_TITLE : `${pageTitle} · ${APP_TITLE}`);
  }
}

export function titleFromPage(detail: () => string | null): void {
  const strategy = inject(TitleStrategy);
  if (!(strategy instanceof AppTitleStrategy)) {
    return;
  }
  effect(() => {
    strategy.setDetail(detail());
  });
  inject(DestroyRef).onDestroy(() => {
    strategy.setDetail(null);
  });
}
