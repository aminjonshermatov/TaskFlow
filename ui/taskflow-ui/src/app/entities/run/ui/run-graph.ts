import { Component, computed, input, linkedSignal, output } from '@angular/core';
import { JOB_STATUS_VIEWS } from '@entities/job/ui/job-status-chip';
import type { RunTask, TriggerRule } from '../model/run';
import { NODE_HEIGHT, NODE_WIDTH, type RunLayout } from '../model/run-layout';
import { TRIGGER_RULE_SHORT, TRIGGER_RULE_TEXT } from './run-task-deps';

export const LABEL_MAX = 22;
const MIN_ZOOM = 0.2;
const MAX_ZOOM = 4;
const CLICK_SLOP = 4;

interface ViewBox {
  readonly x: number;
  readonly y: number;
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

export function zoomAround(
  box: ViewBox,
  factor: number,
  x: number,
  y: number,
  full: ViewBox,
): ViewBox {
  const scale = full.width / (box.width * factor);
  if (scale < MIN_ZOOM || scale > MAX_ZOOM) {
    return box;
  }
  const width = box.width * factor;
  const height = box.height * factor;
  return { x: x - (x - box.x) * factor, y: y - (y - box.y) * factor, width, height };
}

@Component({
  selector: 'tf-run-graph',
  host: { class: 'tf-run-graph' },
  template: `
    @if (layout(); as layout) {
      <svg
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
            <text class="tf-run-graph__name" x="16" y="19">{{ node.label }}</text>
            <text class="tf-run-graph__status" x="16" y="35">
              {{ statusLabel(node.jobId) }}{{ node.rule }}
            </text>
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
  readonly selectJob = output<string>();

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

  protected zoom(event: WheelEvent): void {
    event.preventDefault();
    const svg = event.currentTarget as SVGSVGElement;
    const point = this.toGraph(svg, event.clientX, event.clientY);
    const factor = event.deltaY > 0 ? 1.15 : 1 / 1.15;
    this.viewBox.update((box) => zoomAround(box, factor, point.x, point.y, this.full()));
  }

  protected startPan(event: PointerEvent): void {
    this.suppressClick = false;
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
