import {
  Component,
  DestroyRef,
  type ElementRef,
  LOCALE_ID,
  afterNextRender,
  afterRenderEffect,
  computed,
  effect,
  Injector,
  inject,
  input,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButton } from '@angular/material/button';
import { animationFrameScheduler, auditTime, fromEvent } from 'rxjs';
import { type LogRow, MAX_RENDERED_CHARS } from '../../model/log-window';
import { JOB_STATUS_VIEWS } from '../job-status-chip';
import { LogStore } from './log.store';

export const LOG_ROW_HEIGHT = 20;
export const HISTORY_PREFETCH_ROWS = 50;
export const OVERSCAN_ROWS = 20;

let nextId = 0;

interface Anchor {
  readonly key: string;
  readonly within: number;
}

@Component({
  selector: 'tf-log-terminal',
  imports: [MatButton],
  providers: [LogStore],
  host: { class: 'tf-log-terminal' },
  templateUrl: './log-terminal.html',
  styleUrl: './log-terminal.scss',
})
export class LogTerminal {
  readonly jobId = input.required<string>();
  readonly currentAttempt = input(0);

  protected readonly id = `tf-log-terminal-${String(nextId++)}`;
  protected readonly store = inject(LogStore);
  protected readonly rowHeight = LOG_ROW_HEIGHT;
  protected readonly maxChars = MAX_RENDERED_CHARS;
  protected readonly showTime = signal(true);
  protected readonly tabs = computed(() => {
    const last = Math.max(this.currentAttempt(), this.store.latestSeen());
    return Array.from({ length: last }, (_, index) => index + 1);
  });
  private readonly pinned = signal(false);

  private readonly viewport = viewChild.required<ElementRef<HTMLElement>>('viewport');
  private readonly scrollTop = signal(0);
  private readonly viewportHeight = signal(0);

  protected readonly totalHeight = computed(() => this.store.rows().length * LOG_ROW_HEIGHT);
  protected readonly range = computed(
    () => {
      const total = this.store.rows().length;
      const first = Math.floor(this.scrollTop() / LOG_ROW_HEIGHT) - OVERSCAN_ROWS;
      const last =
        Math.ceil((this.scrollTop() + this.viewportHeight()) / LOG_ROW_HEIGHT) + OVERSCAN_ROWS;
      return { start: Math.max(0, first), end: Math.min(total, Math.max(0, last)) };
    },
    { equal: (a, b) => a.start === b.start && a.end === b.end },
  );
  protected readonly visibleRows = computed(() => {
    const { start, end } = this.range();
    return this.store.rows().slice(start, end);
  });
  private readonly timeFormat = new Intl.DateTimeFormat(inject(LOCALE_ID), {
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    fractionalSecondDigits: 3,
  });
  private anchor: Anchor | null = null;
  private readonly injector = inject(Injector);

  constructor() {
    this.store.show(this.jobId);

    effect(() => {
      const last = Math.max(this.currentAttempt(), this.store.latestSeen());
      untracked(() => {
        this.store.setLastAttempt(last);
        const selected = this.store.attempt();
        if (last > 0 && (selected === null || (!this.pinned() && selected < last))) {
          this.store.selectAttempt(last);
        }
      });
    });
    const destroyRef = inject(DestroyRef);

    afterNextRender(() => {
      const element = this.viewport().nativeElement;
      this.viewportHeight.set(element.clientHeight);
      const resize = new ResizeObserver(() => {
        this.viewportHeight.set(element.clientHeight);
      });
      resize.observe(element);
      destroyRef.onDestroy(() => {
        resize.disconnect();
      });
      fromEvent(element, 'scroll', { passive: true })
        .pipe(auditTime(0, animationFrameScheduler), takeUntilDestroyed(destroyRef))
        .subscribe(() => {
          this.onScroll();
        });
    });

    afterRenderEffect(() => {
      const rows = this.store.rows();
      const following = this.store.following();
      untracked(() => {
        this.keepPosition(rows, following);
      });
    });
  }

  protected statusLabel(status: string): string {
    return status in JOB_STATUS_VIEWS
      ? JOB_STATUS_VIEWS[status as keyof typeof JOB_STATUS_VIEWS].label
      : status;
  }

  protected pick(attempt: number): void {
    this.pinned.set(attempt < Math.max(this.currentAttempt(), this.store.latestSeen()));
    this.anchor = null;
    this.store.selectAttempt(attempt);
  }

  protected onTabKey(event: KeyboardEvent): void {
    const tabs = this.tabs();
    const selected = this.store.attempt();
    if (selected === null || (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight')) {
      return;
    }
    event.preventDefault();
    const index = tabs.indexOf(selected) + (event.key === 'ArrowRight' ? 1 : -1);
    const next = tabs[(index + tabs.length) % tabs.length];
    if (next !== undefined) {
      this.pick(next);
      const tablist = (event.currentTarget as HTMLElement).parentElement;
      afterNextRender(
        () => {
          tablist?.querySelector<HTMLElement>('[aria-selected="true"]')?.focus();
        },
        { injector: this.injector },
      );
    }
  }

  protected time(ts: string): string {
    return this.timeFormat.format(new Date(ts));
  }

  protected follow(): void {
    this.store.follow();
    this.scrollToEnd();
  }

  protected toggleTime(event: Event): void {
    this.showTime.set((event.target as HTMLInputElement).checked);
  }

  private onScroll(): void {
    const element = this.viewport().nativeElement;
    const rows = this.store.rows();
    const top = element.scrollTop;
    this.scrollTop.set(top);
    const atBottom = element.scrollHeight - top - element.clientHeight <= LOG_ROW_HEIGHT;
    const first = Math.floor(top / LOG_ROW_HEIGHT);
    const row = rows[first];
    this.anchor = row === undefined ? null : { key: row.key, within: top - first * LOG_ROW_HEIGHT };
    this.store.setEvictSide(first < rows.length / 2 ? 'bottom' : 'top');

    if (atBottom && !this.store.window().atTail) {
      this.follow();
      return;
    }
    this.store.setFollowing(atBottom);
    if (first < HISTORY_PREFETCH_ROWS) {
      void this.store.loadOlder();
    }
  }

  private keepPosition(rows: readonly LogRow[], following: boolean): void {
    const element = this.viewport().nativeElement;
    if (following) {
      this.scrollToEnd();
      return;
    }
    const anchor = this.anchor;
    if (anchor === null) {
      return;
    }
    const index = rows.findIndex((row) => row.key === anchor.key);
    if (index === -1) {
      return;
    }
    const offset = index * LOG_ROW_HEIGHT + anchor.within;
    if (Math.abs(element.scrollTop - offset) >= 1) {
      element.scrollTop = offset;
      this.scrollTop.set(offset);
    }
  }

  private scrollToEnd(): void {
    const element = this.viewport().nativeElement;
    const end = Math.max(0, this.totalHeight() - element.clientHeight);
    element.scrollTop = end;
    this.scrollTop.set(end);
  }
}
