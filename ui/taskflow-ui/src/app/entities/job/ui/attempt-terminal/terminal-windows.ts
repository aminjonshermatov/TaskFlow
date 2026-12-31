import { DestroyRef, Injectable, InjectionToken, computed, inject, signal } from '@angular/core';
import { BROWSER_WINDOW } from '@shared/browser/browser-window';
import { Subject } from 'rxjs';
import {
  type WindowArea,
  type WindowRect,
  cascadeRect,
  defaultRect,
  fitRect,
  parseRect,
} from './window-geometry';

export const TERMINAL_WINDOW_KEY = 'tf.terminal-window';

export const TERMINAL_WINDOW_STORAGE = new InjectionToken<Storage | null>(
  'TERMINAL_WINDOW_STORAGE',
  {
    providedIn: 'root',
    factory: () => {
      try {
        return inject(BROWSER_WINDOW)?.localStorage ?? null;
      } catch {
        return null;
      }
    },
  },
);

export type TerminalWindowMode = 'normal' | 'minimized' | 'maximized';

export interface TerminalWindowState {
  readonly jobId: string;
  readonly title: string;
  readonly heldUntil: string | null;
  readonly rect: WindowRect;
  readonly mode: TerminalWindowMode;
  readonly order: number;
}

@Injectable({ providedIn: 'root' })
export class TerminalWindows {
  private readonly window = inject(BROWSER_WINDOW);
  private readonly storage = inject(TERMINAL_WINDOW_STORAGE);
  private readonly openers = new Map<string, HTMLElement>();
  private readonly state = signal<readonly TerminalWindowState[]>([]);
  private readonly areaState = signal(this.measure());
  private readonly focusSubject = new Subject<string>();
  private readonly startedSubject = new Subject<string>();
  private lastOrder = 0;

  readonly all = this.state.asReadonly();
  readonly area = this.areaState.asReadonly();
  readonly any = computed(() => this.state().length > 0);
  readonly focusRequests$ = this.focusSubject.asObservable();
  readonly started$ = this.startedSubject.asObservable();

  constructor() {
    const onResize = (): void => {
      this.areaState.set(this.measure());
    };
    this.window?.addEventListener('resize', onResize);
    inject(DestroyRef).onDestroy(() => {
      this.window?.removeEventListener('resize', onResize);
    });
  }

  open(
    jobId: string,
    title: string,
    opener: HTMLElement | null = null,
    heldUntil: string | null = null,
  ): void {
    if (opener !== null) {
      this.openers.set(jobId, opener);
    }
    const existing = this.find(jobId);
    if (existing !== undefined) {
      this.setHeldUntil(jobId, heldUntil);
      if (existing.mode === 'minimized') {
        this.setMode(jobId, 'normal');
      }
      this.raise(jobId);
      this.focusSubject.next(jobId);
      return;
    }
    const area = this.area();
    const rect = cascadeRect(
      this.stored() ?? defaultRect(area),
      this.state().map((other) => other.rect),
      area,
    );
    this.state.update((windows) => [
      ...windows,
      { jobId, title, heldUntil, rect, mode: 'normal', order: ++this.lastOrder },
    ]);
  }

  setHeldUntil(jobId: string, heldUntil: string | null): void {
    const window = this.find(jobId);
    if (window !== undefined && window.heldUntil !== heldUntil) {
      this.change(jobId, { heldUntil });
    }
  }

  close(jobId: string): void {
    this.state.update((windows) => windows.filter((window) => window.jobId !== jobId));
    const opener = this.openers.get(jobId);
    this.openers.delete(jobId);
    if (opener?.isConnected === true) {
      opener.focus();
    }
  }

  raise(jobId: string): void {
    if (this.find(jobId)?.order !== this.lastOrder) {
      this.change(jobId, { order: ++this.lastOrder });
    }
  }

  place(jobId: string, next: (rect: WindowRect, area: WindowArea) => WindowRect): void {
    const current = this.find(jobId)?.rect;
    if (current !== undefined) {
      const area = this.area();
      this.change(jobId, { rect: next(fitRect(current, area), area) });
    }
  }

  remember(jobId: string): void {
    const rect = this.find(jobId)?.rect;
    if (rect === undefined) {
      return;
    }
    try {
      this.storage?.setItem(TERMINAL_WINDOW_KEY, JSON.stringify(rect));
    } catch {
      return;
    }
  }

  setMode(jobId: string, mode: TerminalWindowMode): void {
    this.change(jobId, { mode });
  }

  sessionStarted(jobId: string): void {
    this.startedSubject.next(jobId);
  }

  private find(jobId: string): TerminalWindowState | undefined {
    return this.state().find((window) => window.jobId === jobId);
  }

  private change(jobId: string, change: Partial<TerminalWindowState>): void {
    this.state.update((windows) =>
      windows.map((window) => (window.jobId === jobId ? { ...window, ...change } : window)),
    );
  }

  private stored(): WindowRect | null {
    try {
      return parseRect(this.storage?.getItem(TERMINAL_WINDOW_KEY) ?? null);
    } catch {
      return null;
    }
  }

  private measure(): WindowArea {
    return { width: this.window?.innerWidth ?? 0, height: this.window?.innerHeight ?? 0 };
  }
}
