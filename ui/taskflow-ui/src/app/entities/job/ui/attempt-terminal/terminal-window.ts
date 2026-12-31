import {
  Component,
  DestroyRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  input,
  linkedSignal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { Clock } from '@core/time/clock';
import { filter } from 'rxjs';
import { JobEvents } from '../../data/job-events';
import { JobsStore } from '../../data/jobs.store';
import { AttemptTerminal } from './attempt-terminal';
import { type TerminalWindowState, TerminalWindows } from './terminal-windows';
import {
  RESIZE_EDGES,
  type ResizeEdge,
  type WindowRect,
  fitRect,
  moveRect,
  resizeRect,
} from './window-geometry';

export const COMPACT_WIDTH_PX = 600;
export const KEYBOARD_STEP_PX = 24;

const TRAY_WIDTH_PX = 320;
const TRAY_HEIGHT_PX = 48;
const TRAY_GAP_PX = 8;
const COMPACT_HEIGHT_SHARE = 0.6;

const ARROWS: Readonly<Record<string, readonly [number, number]>> = {
  ArrowLeft: [-KEYBOARD_STEP_PX, 0],
  ArrowRight: [KEYBOARD_STEP_PX, 0],
  ArrowUp: [0, -KEYBOARD_STEP_PX],
  ArrowDown: [0, KEYBOARD_STEP_PX],
};

let nextId = 0;

@Component({
  selector: 'tf-terminal-window',
  imports: [AttemptTerminal, MatIcon, MatIconButton],
  host: {
    class: 'tf-terminal-window',
    role: 'dialog',
    'aria-modal': 'false',
    '[attr.aria-labelledby]': "id + '-title'",
    '[class.tf-terminal-window--minimized]': "window().mode === 'minimized'",
    '[class.tf-terminal-window--maximized]': "window().mode === 'maximized'",
    '[class.tf-terminal-window--fixed]': '!movable()',
    '[style.left.px]': 'box().x',
    '[style.top.px]': 'box().y',
    '[style.width.px]': 'box().width',
    '[style.height.px]': 'box().height',
    '[style.z-index]': 'window().order',
    '(pointerdown)': 'windows.raise(window().jobId)',
    '(focusin)': 'windows.raise(window().jobId)',
  },
  template: `
    <header
      class="tf-terminal-window__bar"
      (mousedown)="keepFocus($event)"
      (pointerdown)="startMove($event)"
      (dblclick)="toggleMaximized($event)"
    >
      <span
        class="tf-terminal-window__state"
        [class]="'tf-terminal-window__state--' + (terminal()?.state() ?? 'connecting')"
      ></span>
      <div
        class="tf-terminal-window__title"
        [id]="id + '-title'"
        role="button"
        tabindex="0"
        [attr.aria-describedby]="id + '-hint'"
        [title]="window().title"
        (keydown)="onArrow($event)"
      >
        <span i18n="@@terminalWindow.title"
          >{{ window().title }} · попытка {{ attempt() }} · терминал</span
        >
      </div>
      <span class="tf-visually-hidden" [id]="id + '-hint'" i18n="@@terminalWindow.keyboardHint"
        >Стрелки двигают окно, Shift со стрелками меняет размер.</span
      >
      @if (window().mode !== 'minimized') {
        <button
          matIconButton
          type="button"
          class="tf-terminal-window__minimize"
          i18n-aria-label="@@terminalWindow.minimize"
          aria-label="Свернуть окно"
          (click)="windows.setMode(window().jobId, 'minimized')"
        >
          <mat-icon svgIcon="tf:minimize" />
        </button>
      }
      @if (window().mode === 'normal') {
        <button
          matIconButton
          type="button"
          class="tf-terminal-window__maximize"
          i18n-aria-label="@@terminalWindow.maximize"
          aria-label="Развернуть окно"
          (click)="windows.setMode(window().jobId, 'maximized')"
        >
          <mat-icon svgIcon="tf:open_in_full" />
        </button>
      } @else {
        <button
          matIconButton
          type="button"
          class="tf-terminal-window__restore"
          i18n-aria-label="@@terminalWindow.restore"
          aria-label="Восстановить окно"
          (click)="restore()"
        >
          <mat-icon
            [svgIcon]="window().mode === 'maximized' ? 'tf:close_fullscreen' : 'tf:open_in_full'"
          />
        </button>
      }
      <button
        #close
        matIconButton
        type="button"
        class="tf-terminal-window__close"
        i18n-aria-label="@@terminalWindow.close"
        aria-label="Закрыть терминал"
        (click)="windows.close(window().jobId)"
      >
        <mat-icon svgIcon="tf:close" />
      </button>
    </header>
    <tf-attempt-terminal
      class="tf-terminal-window__body"
      [jobId]="window().jobId"
      [available]="available()"
      (started)="onStarted()"
      (leave)="closeButton().focus()"
    />
    @if (movable()) {
      @for (edge of edges; track edge) {
        <div
          class="tf-terminal-window__edge"
          [class]="'tf-terminal-window__edge--' + edge"
          (mousedown)="keepFocus($event)"
          (pointerdown)="startResize($event, edge)"
        ></div>
      }
    }
  `,
  styleUrl: './terminal-window.scss',
})
export class TerminalWindow {
  readonly window = input.required<TerminalWindowState>();
  readonly trayIndex = input(0);

  protected readonly id = `tf-terminal-window-${String(nextId++)}`;
  protected readonly windows = inject(TerminalWindows);
  protected readonly edges = RESIZE_EDGES;
  private readonly jobs = inject(JobsStore);
  private readonly injector = inject(Injector);

  protected readonly terminal = viewChild(AttemptTerminal);
  protected readonly closeButton = viewChild.required('close', { read: MatIconButton });

  private readonly now = toSignal(inject(Clock).now$, { initialValue: Date.now() });
  private readonly job = computed(() => this.jobs.entityMap()[this.window().jobId]);
  protected readonly available = computed(() => {
    const { heldUntil } = this.window();
    return (
      this.job()?.status === 'running' || (heldUntil !== null && Date.parse(heldUntil) > this.now())
    );
  });
  protected readonly attempt = linkedSignal({
    source: () => this.window().jobId,
    computation: () => this.currentAttempt(),
  });

  private readonly compact = computed(() => this.windows.area().width < COMPACT_WIDTH_PX);
  protected readonly movable = computed(() => this.window().mode === 'normal' && !this.compact());
  protected readonly box = computed((): WindowRect => {
    const area = this.windows.area();
    const { mode, rect } = this.window();
    if (mode === 'minimized') {
      const width = Math.min(TRAY_WIDTH_PX, area.width);
      const perRow = Math.max(1, Math.floor(area.width / (width + TRAY_GAP_PX)));
      const index = this.trayIndex();
      const row = Math.floor(index / perRow) + 1;
      return {
        x: (index % perRow) * (width + TRAY_GAP_PX),
        y: area.height - row * (TRAY_HEIGHT_PX + TRAY_GAP_PX),
        width,
        height: TRAY_HEIGHT_PX,
      };
    }
    if (mode === 'maximized') {
      return { x: 0, y: 0, ...area };
    }
    if (this.compact()) {
      const height = Math.round(area.height * COMPACT_HEIGHT_SHARE);
      return { x: 0, y: area.height - height, width: area.width, height };
    }
    return fitRect(rect, area);
  });

  constructor() {
    const destroyRef = inject(DestroyRef);
    inject(JobEvents).batches$.pipe(takeUntilDestroyed()).subscribe();
    this.windows.focusRequests$
      .pipe(
        filter((jobId) => jobId === this.window().jobId),
        takeUntilDestroyed(),
      )
      .subscribe(() => {
        this.focusTerminal(true);
      });
    queueMicrotask(() => {
      if (!destroyRef.destroyed) {
        destroyRef.onDestroy(this.jobs.retain([this.window().jobId]));
      }
    });
  }

  protected onStarted(): void {
    this.attempt.set(this.currentAttempt());
    this.windows.sessionStarted(this.window().jobId);
  }

  protected restore(): void {
    this.windows.setMode(this.window().jobId, 'normal');
    this.focusTerminal();
  }

  protected toggleMaximized(event: Event): void {
    if (this.compact() || this.isControl(event)) {
      return;
    }
    if (this.window().mode === 'normal') {
      this.windows.setMode(this.window().jobId, 'maximized');
    } else {
      this.restore();
    }
  }

  protected keepFocus(event: Event): void {
    if (!this.isControl(event)) {
      event.preventDefault();
    }
  }

  protected startMove(event: PointerEvent): void {
    if (this.movable() && !this.isControl(event)) {
      this.drag(event, (rect, dx, dy) => moveRect(rect, dx, dy, this.windows.area()));
    }
  }

  protected startResize(event: PointerEvent, edge: ResizeEdge): void {
    this.drag(event, (rect, dx, dy) => resizeRect(rect, edge, dx, dy, this.windows.area()));
  }

  protected onArrow(event: KeyboardEvent): void {
    const step = ARROWS[event.key];
    if (step === undefined || !this.movable()) {
      return;
    }
    event.preventDefault();
    const [dx, dy] = step;
    const { jobId } = this.window();
    this.windows.place(jobId, (rect, area) =>
      event.shiftKey ? resizeRect(rect, 'se', dx, dy, area) : moveRect(rect, dx, dy, area),
    );
    this.windows.remember(jobId);
  }

  private drag(
    event: PointerEvent,
    apply: (rect: WindowRect, dx: number, dy: number) => WindowRect,
  ): void {
    if (event.button !== 0) {
      return;
    }
    const handle = event.currentTarget as HTMLElement;
    const { jobId } = this.window();
    const start = this.box();
    const { clientX, clientY, pointerId } = event;
    const listening = new AbortController();
    const options = { signal: listening.signal };
    handle.setPointerCapture(pointerId);
    handle.addEventListener(
      'pointermove',
      (move) => {
        this.windows.place(jobId, () =>
          apply(start, move.clientX - clientX, move.clientY - clientY),
        );
      },
      options,
    );
    handle.addEventListener(
      'lostpointercapture',
      () => {
        listening.abort();
        this.windows.remember(jobId);
        this.focusTerminal();
      },
      options,
    );
  }

  private focusTerminal(reopen = false): void {
    afterNextRender(
      () => {
        const terminal = this.terminal();
        if (reopen && this.available() && terminal?.state() === 'closed') {
          terminal.reopen();
        } else {
          terminal?.focus();
        }
      },
      { injector: this.injector },
    );
  }

  private currentAttempt(): number {
    return untracked(() => this.job()?.currentAttempt ?? 1);
  }

  private isControl(event: Event): boolean {
    return event.target instanceof Element && event.target.closest('button') !== null;
  }
}
