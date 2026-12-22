import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { type RouterStateSnapshot, TitleStrategy } from '@angular/router';

export const APP_TITLE = 'TaskFlow';

interface PageTitleEntry {
  readonly text: string;
}

@Injectable({ providedIn: 'root' })
export class PageTitle {
  private readonly current = signal<PageTitleEntry | null>(null);

  readonly detail = computed(() => this.current()?.text ?? null);

  set(text: string): () => void {
    const entry: PageTitleEntry = { text };
    this.current.set(entry);
    return () => {
      if (this.current() === entry) {
        this.current.set(null);
      }
    };
  }
}

@Injectable()
export class AppTitleStrategy extends TitleStrategy {
  private readonly title = inject(Title);
  private readonly page = inject(PageTitle);
  private readonly routeTitle = signal<string | undefined>(undefined);

  constructor() {
    super();
    effect(() => {
      const pageTitle = this.page.detail() ?? this.routeTitle();
      this.title.setTitle(pageTitle === undefined ? APP_TITLE : `${pageTitle} · ${APP_TITLE}`);
    });
  }

  override updateTitle(snapshot: RouterStateSnapshot): void {
    this.routeTitle.set(this.buildTitle(snapshot));
  }
}

export function titleFromPage(detail: () => string | null): void {
  const page = inject(PageTitle);
  const text = computed(detail);
  effect((onCleanup) => {
    const current = text();
    if (current !== null) {
      onCleanup(page.set(current));
    }
  });
}
