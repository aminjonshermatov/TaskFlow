import { DOCUMENT } from '@angular/common';
import {
  Component,
  DestroyRef,
  type ElementRef,
  afterRenderEffect,
  computed,
  inject,
  input,
  linkedSignal,
  output,
  viewChild,
} from '@angular/core';
import { MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { registerIcons } from '@core/icons/icons';
import { JOB_STATUS_VIEWS } from '@entities/job/ui/job-status-chip';
import fitScreen from '@material-symbols/svg-400/outlined/fit_screen.svg';
import fullscreen from '@material-symbols/svg-400/outlined/fullscreen.svg';
import fullscreenExit from '@material-symbols/svg-400/outlined/fullscreen_exit.svg';
import zoomIn from '@material-symbols/svg-400/outlined/zoom_in.svg';
import zoomOut from '@material-symbols/svg-400/outlined/zoom_out.svg';
import type { RunTask, TriggerRule } from '../model/run';
import { NODE_HEIGHT, NODE_WIDTH, type RunLayout } from '../model/run-layout';
import { TRIGGER_RULE_SHORT, TRIGGER_RULE_TEXT } from './run-task-deps';

export const LABEL_MAX = 22;
export const MAX_PIXELS_PER_UNIT = 2;
export const READABLE_PIXELS_PER_UNIT = 1;
const READABLE_FIT = 0.6;
const START_MARGIN = 16;
export const BUTTON_ZOOM = 1.5;
const MIN_OF_FIT = 0.5;
const WHEEL_SPEED = 0.002;
const WHEEL_LINE_PIXELS = 16;
const CLICK_SLOP = 4;
export const ZOOM_ANIMATION_MS = 200;

export const GRAPH_TOOL_LABELS = {
  zoomIn: $localize`:@@runGraph.zoomIn:Приблизить`,
  zoomOut: $localize`:@@runGraph.zoomOut:Отдалить`,
  fit: $localize`:@@runGraph.fit:Показать целиком`,
  fullscreen: $localize`:@@runGraph.fullscreen:Во весь экран`,
} as const;

const GRAPH_ICONS = {
  fit_screen: fitScreen,
  fullscreen,
  fullscreen_exit: fullscreenExit,
  zoom_in: zoomIn,
  zoom_out: zoomOut,
};

interface ViewBox {
  readonly x: number;
  readonly y: number;
  readonly width: number;
  readonly height: number;
}

export interface Viewport {
  readonly width: number;
  readonly height: number;
}

interface GraphNode {
  readonly jobId: string;
  readonly transform: string;
  readonly label: string;
  readonly title: string;
  readonly rule: string;
}

export function nodeLabel(text: string): string {
  const chars = Array.from(text);
  return chars.length > LABEL_MAX ? `${chars.slice(0, LABEL_MAX - 1).join('')}…` : text;
}

export function pixelsPerUnit(box: ViewBox, viewport: Viewport): number {
  return Math.min(viewport.width / box.width, viewport.height / box.height);
}

export function zoomAround(
  box: ViewBox,
  factor: number,
  x: number,
  y: number,
  full: ViewBox,
  viewport: Viewport,
): ViewBox {
  const fit = pixelsPerUnit(full, viewport);
  const current = pixelsPerUnit(box, viewport);
  const wanted = current / factor;
  const allowed = Math.min(Math.max(wanted, fit * MIN_OF_FIT), Math.max(MAX_PIXELS_PER_UNIT, fit));
  const applied = current / allowed;
  if (Math.abs(applied - 1) < 1e-9) {
    return box;
  }
  return {
    x: x - (x - box.x) * applied,
    y: y - (y - box.y) * applied,
    width: box.width * applied,
    height: box.height * applied,
  };
}

export const MAX_FIT_PIXELS_PER_UNIT = 1;

export function fittedView(full: ViewBox, viewport: Viewport): ViewBox {
  const scale = pixelsPerUnit(full, viewport);
  if (scale <= MAX_FIT_PIXELS_PER_UNIT) {
    return full;
  }
  const width = viewport.width / MAX_FIT_PIXELS_PER_UNIT;
  const height = viewport.height / MAX_FIT_PIXELS_PER_UNIT;
  return {
    x: full.x + full.width / 2 - width / 2,
    y: full.y + full.height / 2 - height / 2,
    width,
    height,
  };
}

export function initialView(full: ViewBox, viewport: Viewport, layout: RunLayout): ViewBox {
  if (pixelsPerUnit(full, viewport) >= READABLE_FIT || layout.nodes.length === 0) {
    return fittedView(full, viewport);
  }
  const start = layout.nodes.reduce((best, node) =>
    node.x < best.x || (node.x === best.x && node.y < best.y) ? node : best,
  );
  const width = viewport.width / READABLE_PIXELS_PER_UNIT;
  const height = viewport.height / READABLE_PIXELS_PER_UNIT;
  return {
    x: start.x - START_MARGIN,
    y: start.y + NODE_HEIGHT / 2 - height / 2,
    width,
    height,
  };
}

export function easeOut(t: number): number {
  return 1 - (1 - t) ** 3;
}

export function blendBoxes(from: ViewBox, to: ViewBox, t: number): ViewBox {
  const mix = (a: number, b: number): number => a + (b - a) * t;
  return {
    x: mix(from.x, to.x),
    y: mix(from.y, to.y),
    width: mix(from.width, to.width),
    height: mix(from.height, to.height),
  };
}

export function wheelFactor(event: Pick<WheelEvent, 'deltaY' | 'deltaMode'>): number {
  const pixels =
    event.deltaMode === WheelEvent.DOM_DELTA_LINE ? event.deltaY * WHEEL_LINE_PIXELS : event.deltaY;
  return Math.min(Math.max(Math.exp(pixels * WHEEL_SPEED), 0.5), 2);
}

@Component({
  selector: 'tf-run-graph',
  imports: [MatIcon, MatIconButton],
  host: { class: 'tf-run-graph' },
  template: `
    @if (layout(); as layout) {
      <div
        class="tf-run-graph__tools"
        role="toolbar"
        i18n-aria-label="@@runGraph.tools"
        aria-label="Масштаб"
      >
        <button
          matIconButton
          type="button"
          class="tf-run-graph__zoom-in"
          [attr.aria-label]="labels.zoomIn"
          [title]="labels.zoomIn"
          (click)="zoomBy(1 / zoomStep)"
        >
          <mat-icon svgIcon="tf:zoom_in" />
        </button>
        <button
          matIconButton
          type="button"
          class="tf-run-graph__zoom-out"
          [attr.aria-label]="labels.zoomOut"
          [title]="labels.zoomOut"
          (click)="zoomBy(zoomStep)"
        >
          <mat-icon svgIcon="tf:zoom_out" />
        </button>
        <button
          matIconButton
          type="button"
          class="tf-run-graph__fit"
          [attr.aria-label]="labels.fit"
          [title]="labels.fit"
          (click)="fit()"
        >
          <mat-icon svgIcon="tf:fit_screen" />
        </button>
        <button
          matIconButton
          type="button"
          class="tf-run-graph__fullscreen"
          [attr.aria-pressed]="fullscreen()"
          [attr.aria-label]="labels.fullscreen"
          [title]="labels.fullscreen"
          (click)="toggleFullscreen.emit()"
        >
          <mat-icon [svgIcon]="fullscreen() ? 'tf:fullscreen_exit' : 'tf:fullscreen'" />
        </button>
      </div>
      <svg
        #canvas
        class="tf-run-graph__canvas"
        [attr.viewBox]="viewBoxAttr()"
        preserveAspectRatio="xMidYMid meet"
        role="group"
        i18n-aria-label="@@runGraph.label"
        aria-label="Граф задач"
        (wheel)="zoom($event)"
        (pointerdown)="startPan($event)"
        (pointermove)="pan($event)"
        (pointerup)="endPan($event)"
        (pointercancel)="endPan($event)"
      >
        <defs>
          <marker
            id="tf-run-graph-arrow"
            viewBox="0 0 10 10"
            refX="10"
            refY="5"
            markerWidth="8"
            markerHeight="8"
            orient="auto"
          >
            <path d="M0 0 L10 5 L0 10 z" class="tf-run-graph__arrow" />
          </marker>
        </defs>
        @for (edge of layout.edges; track edge.id) {
          <path
            class="tf-run-graph__edge"
            [attr.d]="edge.path"
            marker-end="url(#tf-run-graph-arrow)"
          />
        }
        @for (node of nodes(); track node.jobId) {
          <g
            [attr.class]="nodeClass(node.jobId)"
            [attr.transform]="node.transform"
            role="button"
            tabindex="0"
            [attr.aria-label]="node.title"
            [attr.aria-pressed]="node.jobId === selectedJobId()"
            (click)="clicked(node.jobId)"
            (keydown.enter)="selectJob.emit(node.jobId)"
            (keydown.space)="selectJob.emit(node.jobId); $event.preventDefault()"
          >
            <title>{{ node.title }}</title>
            <rect class="tf-run-graph__box" [attr.width]="width" [attr.height]="height" rx="8" />
            <rect class="tf-run-graph__stripe" width="6" [attr.height]="height" rx="3" />
            @if (subtitle(node); as text) {
              <text class="tf-run-graph__name" x="16" y="19">{{ node.label }}</text>
              <text class="tf-run-graph__status" x="16" y="35">{{ text }}</text>
            } @else {
              <text class="tf-run-graph__name tf-run-graph__name--alone" x="16" [attr.y]="middle">
                {{ node.label }}
              </text>
            }
          </g>
        }
      </svg>
    }
  `,
  styles: `
    :host {
      display: block;
      position: relative;
      min-height: 20rem;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: 12px;
      background: var(--mat-sys-surface-container-lowest);
      overflow: hidden;
      touch-action: none;
    }

    .tf-run-graph__tools {
      position: absolute;
      top: 0.5rem;
      right: 0.5rem;
      z-index: 1;
      display: flex;
      gap: 0.125rem;
      padding: 0.125rem;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: 999px;
      background: var(--mat-sys-surface-container);
    }

    .tf-run-graph__canvas {
      display: block;
      width: 100%;
      height: 100%;
      cursor: grab;
      user-select: none;
    }

    .tf-run-graph__edge {
      fill: none;
      stroke: var(--mat-sys-outline);
      stroke-width: 1.5;
    }

    .tf-run-graph__arrow {
      fill: var(--mat-sys-outline);
    }

    .tf-run-graph__node {
      --tf-node-color: var(--mat-sys-outline);
      cursor: pointer;
      outline: none;
    }

    .tf-run-graph__box {
      fill: var(--mat-sys-surface-container);
      stroke: color-mix(in srgb, var(--tf-node-color) 60%, transparent);
      stroke-width: 1.5;
    }

    .tf-run-graph__node:focus-visible .tf-run-graph__box,
    .tf-run-graph__node--selected .tf-run-graph__box {
      stroke: var(--mat-sys-primary);
      stroke-width: 3;
    }

    .tf-run-graph__stripe {
      fill: var(--tf-node-color);
    }

    .tf-run-graph__name {
      font: var(--mat-sys-label-large);
      fill: var(--mat-sys-on-surface);
    }

    .tf-run-graph__name--alone {
      dominant-baseline: central;
    }

    .tf-run-graph__status {
      font: var(--mat-sys-label-small);
      fill: var(--tf-node-color);
    }

    .tf-run-graph__node--blocked {
      --tf-node-color: var(--tf-status-blocked);
    }
    .tf-run-graph__node--scheduled {
      --tf-node-color: var(--tf-status-scheduled);
    }
    .tf-run-graph__node--queued {
      --tf-node-color: var(--tf-status-queued);
    }
    .tf-run-graph__node--running {
      --tf-node-color: var(--tf-status-running);
    }
    .tf-run-graph__node--retrying {
      --tf-node-color: var(--tf-status-retrying);
    }
    .tf-run-graph__node--succeeded {
      --tf-node-color: var(--tf-status-succeeded);
    }
    .tf-run-graph__node--failed {
      --tf-node-color: var(--tf-status-failed);
    }
    .tf-run-graph__node--timed_out {
      --tf-node-color: var(--tf-status-timed-out);
    }
    .tf-run-graph__node--out_of_memory {
      --tf-node-color: var(--tf-status-out-of-memory);
    }
    .tf-run-graph__node--lost {
      --tf-node-color: var(--tf-status-lost);
    }
    .tf-run-graph__node--canceled {
      --tf-node-color: var(--tf-status-canceled);
    }
    .tf-run-graph__node--upstream_failed {
      --tf-node-color: var(--tf-status-upstream-failed);
    }
  `,
})
export class RunGraph {
  readonly layout = input.required<RunLayout | null>();
  readonly names = input.required<ReadonlyMap<string, string>>();
  readonly rules = input<ReadonlyMap<string, TriggerRule>>(new Map());
  readonly statusByJob = input.required<ReadonlyMap<string, RunTask['status']>>();
  readonly selectedJobId = input<string | null>(null);
  readonly fullscreen = input(false);
  readonly selectJob = output<string>();
  readonly toggleFullscreen = output();

  protected readonly zoomStep = BUTTON_ZOOM;
  protected readonly labels = GRAPH_TOOL_LABELS;
  private readonly canvas = viewChild<ElementRef<SVGSVGElement>>('canvas');

  private readonly window = inject(DOCUMENT).defaultView;
  private startedFor: RunLayout | null = null;
  private animationFrame: number | null = null;
  private animationTarget: ViewBox | null = null;

  constructor() {
    registerIcons(GRAPH_ICONS);
    afterRenderEffect(() => {
      const layout = this.layout();
      const svg = this.canvas()?.nativeElement;
      if (
        layout === null ||
        svg === undefined ||
        layout === this.startedFor ||
        svg.clientWidth === 0
      ) {
        return;
      }
      this.startedFor = layout;
      this.viewBox.set(initialView(this.full(), this.viewportOf(svg), layout));
      this.autoFit = pixelsPerUnit(this.full(), this.viewportOf(svg)) >= READABLE_FIT;
      this.watchSize(svg);
    });
    inject(DestroyRef).onDestroy(() => {
      this.stopAnimation();
      this.resizes?.disconnect();
    });
  }

  protected readonly width = NODE_WIDTH;
  protected readonly height = NODE_HEIGHT;

  private readonly full = computed((): ViewBox => {
    const layout = this.layout();
    return {
      x: 0,
      y: 0,
      width: Math.max(layout?.width ?? 1, 1),
      height: Math.max(layout?.height ?? 1, 1),
    };
  });
  private readonly viewBox = linkedSignal(() => this.full());
  protected readonly viewBoxAttr = computed(() => {
    const box = this.viewBox();
    return `${String(box.x)} ${String(box.y)} ${String(box.width)} ${String(box.height)}`;
  });

  protected readonly nodes = computed((): readonly GraphNode[] => {
    const names = this.names();
    const rules = this.rules();
    return (this.layout()?.nodes ?? []).map((node) => {
      const name = names.get(node.jobId) ?? node.jobId;
      const rule = rules.get(node.jobId) ?? 'all_success';
      const custom = rule !== 'all_success';
      return {
        jobId: node.jobId,
        transform: `translate(${String(node.x)} ${String(node.y)})`,
        label: nodeLabel(name),
        title: custom ? `${name} — ${TRIGGER_RULE_TEXT[rule]}` : name,
        rule: custom ? ` · ${TRIGGER_RULE_SHORT[rule]}` : '',
      };
    });
  });

  private panFrom: {
    readonly x: number;
    readonly y: number;
    readonly box: ViewBox;
    moved: boolean;
  } | null = null;
  private suppressClick = false;

  protected nodeClass(jobId: string): string {
    const status = this.statusByJob().get(jobId) ?? 'blocked';
    const selected = jobId === this.selectedJobId() ? ' tf-run-graph__node--selected' : '';
    return `tf-run-graph__node tf-run-graph__node--${status}${selected}`;
  }

  protected readonly middle = NODE_HEIGHT / 2;

  protected subtitle(node: GraphNode): string {
    return `${this.statusLabel(node.jobId)}${node.rule}`;
  }

  protected statusLabel(jobId: string): string {
    const status = this.statusByJob().get(jobId);
    return status === undefined ? '' : JOB_STATUS_VIEWS[status].label;
  }

  protected clicked(jobId: string): void {
    if (this.suppressClick) {
      this.suppressClick = false;
      return;
    }
    this.selectJob.emit(jobId);
  }

  private autoFit = false;
  private resizes: ResizeObserver | null = null;

  private watchSize(svg: SVGSVGElement): void {
    if (this.resizes !== null || typeof ResizeObserver === 'undefined') {
      return;
    }
    this.resizes = new ResizeObserver(() => {
      if (this.autoFit && svg.clientWidth > 0) {
        this.viewBox.set(fittedView(this.full(), this.viewportOf(svg)));
      }
    });
    this.resizes.observe(svg);
  }

  protected zoom(event: WheelEvent): void {
    this.autoFit = false;
    event.preventDefault();
    this.stopAnimation();
    const svg = event.currentTarget as SVGSVGElement;
    const point = this.toGraph(svg, event.clientX, event.clientY);
    this.zoomAt(svg, wheelFactor(event), point.x, point.y);
  }

  protected zoomBy(factor: number): void {
    this.autoFit = false;
    const svg = this.canvas()?.nativeElement;
    if (svg === undefined) {
      return;
    }
    const box = this.animationTarget ?? this.viewBox();
    const viewport = this.viewportOf(svg);
    const x = box.x + box.width / 2;
    const y = box.y + box.height / 2;
    this.animateTo(zoomAround(box, factor, x, y, this.full(), viewport));
  }

  protected fit(): void {
    this.autoFit = true;
    const svg = this.canvas()?.nativeElement;
    this.animateTo(svg === undefined ? this.full() : fittedView(this.full(), this.viewportOf(svg)));
  }

  private zoomAt(svg: SVGSVGElement, factor: number, x: number, y: number): void {
    const viewport = this.viewportOf(svg);
    this.viewBox.update((box) => zoomAround(box, factor, x, y, this.full(), viewport));
  }

  private viewportOf(svg: SVGSVGElement): Viewport {
    return { width: Math.max(svg.clientWidth, 1), height: Math.max(svg.clientHeight, 1) };
  }

  private animateTo(target: ViewBox): void {
    this.stopAnimation();
    const view = this.window;
    const reduced = view?.matchMedia('(prefers-reduced-motion: reduce)').matches ?? true;
    if (view === null || reduced) {
      this.viewBox.set(target);
      return;
    }
    const from = this.viewBox();
    const started = view.performance.now();
    this.animationTarget = target;
    const step = (now: number): void => {
      const t = Math.min((now - started) / ZOOM_ANIMATION_MS, 1);
      this.viewBox.set(t === 1 ? target : blendBoxes(from, target, easeOut(t)));
      this.animationFrame = t === 1 ? null : view.requestAnimationFrame(step);
      if (t === 1) {
        this.animationTarget = null;
      }
    };
    this.animationFrame = view.requestAnimationFrame(step);
  }

  private stopAnimation(): void {
    if (this.animationFrame !== null) {
      this.window?.cancelAnimationFrame(this.animationFrame);
    }
    this.animationFrame = null;
    this.animationTarget = null;
  }

  protected startPan(event: PointerEvent): void {
    this.suppressClick = false;
    this.stopAnimation();
    if (event.button !== 0) {
      return;
    }
    this.panFrom = { x: event.clientX, y: event.clientY, box: this.viewBox(), moved: false };
  }

  protected pan(event: PointerEvent): void {
    const from = this.panFrom;
    if (from === null) {
      return;
    }
    const dx = event.clientX - from.x;
    const dy = event.clientY - from.y;
    if (!from.moved && Math.hypot(dx, dy) < CLICK_SLOP) {
      return;
    }
    if (!from.moved) {
      from.moved = true;
      (event.currentTarget as SVGSVGElement).setPointerCapture(event.pointerId);
    }
    const svg = event.currentTarget as SVGSVGElement;
    const scale = from.box.width / Math.max(svg.clientWidth, 1);
    this.autoFit = false;
    this.viewBox.set({ ...from.box, x: from.box.x - dx * scale, y: from.box.y - dy * scale });
  }

  protected endPan(event: PointerEvent): void {
    if (this.panFrom?.moved === true) {
      this.suppressClick = true;
      (event.currentTarget as SVGSVGElement).releasePointerCapture(event.pointerId);
    }
    this.panFrom = null;
  }

  private toGraph(svg: SVGSVGElement, clientX: number, clientY: number): { x: number; y: number } {
    const matrix = svg.getScreenCTM();
    if (matrix === null) {
      const box = this.viewBox();
      return { x: box.x + box.width / 2, y: box.y + box.height / 2 };
    }
    const point = new DOMPoint(clientX, clientY).matrixTransform(matrix.inverse());
    return { x: point.x, y: point.y };
  }
}
