import { DOCUMENT } from '@angular/common';
import {
  Component,
  type ElementRef,
  afterRenderEffect,
  type Signal,
  computed,
  inject,
  input,
  linkedSignal,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { isCtrlShortcut } from '@shared/keyboard/shortcut';
import { NODE_HEIGHT, NODE_WIDTH, edgePath } from '@entities/run/model/run-layout';
import type { NodePosition } from '@entities/template/model/template';
import { nodeLabel, wheelFactor, zoomAround } from '@entities/run/ui/run-graph';
import {
  type EdgeProblem,
  type EditorEdge,
  type EditorTask,
  GRID,
  edgeProblem,
  snap,
} from './editor-model';

export type EditorSelection =
  | { readonly kind: 'task'; readonly id: string }
  | { readonly kind: 'tasks'; readonly ids: readonly string[] }
  | { readonly kind: 'edge'; readonly parent: string; readonly child: string };

export const EDGE_PROBLEM_TEXT: Readonly<Record<EdgeProblem, string>> = {
  self: $localize`:@@editor.edge.self:Задача не может зависеть от себя`,
  duplicate: $localize`:@@editor.edge.duplicate:Такое ребро уже есть`,
  cycle: $localize`:@@editor.edge.cycle:Ребро замкнёт цикл`,
};

const CLICK_SLOP = 4;
const KEY_STEP = GRID;
const KEY_STEP_FAST = GRID * 4;
const MARGIN = 64;
const MIN_WIDTH = 640;
const MIN_HEIGHT = 360;

interface ViewBox {
  readonly x: number;
  readonly y: number;
  readonly width: number;
  readonly height: number;
}

export function selectedIds(selection: EditorSelection | null): readonly string[] {
  if (selection?.kind === 'task') {
    return [selection.id];
  }
  return selection?.kind === 'tasks' ? selection.ids : [];
}

export function selectionOf(ids: readonly string[]): EditorSelection | null {
  if (ids.length === 0) {
    return null;
  }
  return ids.length === 1 ? { kind: 'task', id: ids[0] ?? '' } : { kind: 'tasks', ids };
}

function withModifier(event: MouseEvent | KeyboardEvent): boolean {
  return event.shiftKey || event.ctrlKey || event.metaKey;
}

type Gesture =
  | {
      readonly kind: 'pan';
      readonly x: number;
      readonly y: number;
      readonly box: ViewBox;
      moved: boolean;
    }
  | {
      readonly kind: 'drag';
      readonly task: EditorTask;
      readonly group: readonly { readonly task: EditorTask; readonly from: NodePosition }[];
      readonly start: NodePosition;
      readonly toggle: boolean;
      moved: boolean;
    }
  | { readonly kind: 'band'; readonly start: NodePosition }
  | { readonly kind: 'connect'; readonly parent: string };

@Component({
  selector: 'tf-editor-canvas',
  host: { class: 'tf-editor-canvas' },
  template: `
    <svg
      #canvas
      class="tf-editor-canvas__svg"
      [attr.viewBox]="viewBoxAttr()"
      preserveAspectRatio="xMidYMid meet"
      role="group"
      i18n-aria-label="@@editor.canvas"
      aria-label="Граф шаблона"
      (wheel)="zoom($event)"
      (pointerdown)="startPan($event)"
      (pointermove)="move($event)"
      (pointerup)="end($event)"
      (pointercancel)="cancel()"
      (keydown)="keyOnCanvas($event)"
      tabindex="0"
    >
      <defs>
        <marker
          id="tf-editor-arrow"
          viewBox="0 0 10 10"
          refX="10"
          refY="5"
          markerWidth="8"
          markerHeight="8"
          orient="auto"
        >
          <path d="M0 0 L10 5 L0 10 z" class="tf-editor-canvas__arrow" />
        </marker>
      </defs>
      @for (edge of edgeViews(); track edge.id) {
        <g
          class="tf-editor-canvas__edge"
          [class.tf-editor-canvas__edge--selected]="isEdgeSelected(edge.parent, edge.child)"
          [class.tf-editor-canvas__edge--active]="edgeTone(edge.parent, edge.child) === 'active'"
          [class.tf-editor-canvas__edge--dim]="edgeTone(edge.parent, edge.child) === 'dim'"
          (pointerdown)="$event.stopPropagation()"
          (click)="selectEdge(edge.parent, edge.child)"
        >
          <path class="tf-editor-canvas__edge-hit" [attr.d]="edge.path()" />
          <path
            class="tf-editor-canvas__edge-line"
            [attr.d]="edge.path()"
            marker-end="url(#tf-editor-arrow)"
          />
        </g>
      }
      @if (band(); as box) {
        <rect
          class="tf-editor-canvas__band"
          [attr.x]="box.x"
          [attr.y]="box.y"
          [attr.width]="box.width"
          [attr.height]="box.height"
        />
      }
      @if (pending(); as line) {
        <path class="tf-editor-canvas__pending" [attr.d]="line.path" />
        @if (line.problem; as problem) {
          <text class="tf-editor-canvas__problem" [attr.x]="line.x + 12" [attr.y]="line.y - 8">
            {{ problem }}
          </text>
        }
      }
      @for (task of tasks(); track task.id) {
        <g
          class="tf-editor-canvas__node"
          [class.tf-editor-canvas__node--selected]="isSelected(task.id)"
          [class.tf-editor-canvas__node--invalid]="invalid().has(task.id)"
          [attr.data-task]="task.id"
          [attr.transform]="transformOf(task)"
          role="button"
          tabindex="0"
          [attr.aria-label]="task.key()"
          [attr.aria-pressed]="isSelected(task.id)"
          (pointerdown)="startDrag($event, task)"
          (pointerenter)="hovered.set(task.id)"
          (pointerleave)="hovered.set(null)"
          (keydown)="keyOnNode($event, task)"
        >
          <rect class="tf-editor-canvas__box" [attr.width]="width" [attr.height]="height" rx="8" />
          <text class="tf-editor-canvas__key" x="12" y="19">{{ label(task.key()) }}</text>
          <text class="tf-editor-canvas__command" x="12" y="35">
            {{ label(task.draft().command) }}
          </text>
          <circle
            class="tf-editor-canvas__port"
            [attr.cx]="width"
            [attr.cy]="height / 2"
            r="7"
            (pointerdown)="startConnect($event, task)"
          >
            <title i18n="@@editor.port">Потяните к другой задаче, чтобы добавить зависимость</title>
          </circle>
        </g>
      }
    </svg>
  `,
  styles: `
    :host {
      display: block;
      position: relative;
      min-height: 16rem;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: 12px;
      background:
        radial-gradient(circle, var(--mat-sys-outline-variant) 1px, transparent 1px) 0 0 / 16px 16px,
        var(--mat-sys-surface-container-lowest);
      overflow: hidden;
      touch-action: none;
    }

    .tf-editor-canvas__svg {
      display: block;
      width: 100%;
      height: 100%;
      cursor: grab;
      user-select: none;
    }

    .tf-editor-canvas__edge {
      cursor: pointer;
    }

    .tf-editor-canvas__edge-hit {
      fill: none;
      stroke: transparent;
      stroke-width: 12;
    }

    .tf-editor-canvas__edge-line,
    .tf-editor-canvas__pending {
      fill: none;
      stroke: var(--mat-sys-outline);
      stroke-width: 1.5;
    }

    .tf-editor-canvas__pending {
      stroke-dasharray: 6 4;
    }

    .tf-editor-canvas__pending,
    .tf-editor-canvas__problem,
    .tf-editor-canvas__band {
      pointer-events: none;
    }

    .tf-editor-canvas__band {
      fill: color-mix(in srgb, var(--mat-sys-primary) 12%, transparent);
      stroke: var(--mat-sys-primary);
      stroke-dasharray: 4 3;
    }

    .tf-editor-canvas__svg:focus-visible {
      outline: 2px solid var(--mat-sys-primary);
      outline-offset: -2px;
    }

    .tf-editor-canvas__edge-line {
      transition:
        opacity 120ms ease-out,
        stroke 120ms ease-out;
    }

    @media (prefers-reduced-motion: reduce) {
      .tf-editor-canvas__edge-line {
        transition: none;
      }
    }

    .tf-editor-canvas__edge--active .tf-editor-canvas__edge-line {
      stroke: var(--mat-sys-primary);
      stroke-width: 2;
    }

    .tf-editor-canvas__edge--dim .tf-editor-canvas__edge-line {
      opacity: 0.35;
    }

    .tf-editor-canvas__edge--selected .tf-editor-canvas__edge-line {
      stroke: var(--mat-sys-primary);
      stroke-width: 3;
    }

    .tf-editor-canvas__arrow {
      fill: var(--mat-sys-outline);
    }

    .tf-editor-canvas__problem {
      font: var(--mat-sys-label-medium);
      fill: var(--mat-sys-error);
    }

    .tf-editor-canvas__node {
      cursor: move;
      outline: none;
    }

    .tf-editor-canvas__box {
      fill: var(--mat-sys-surface-container);
      stroke: var(--mat-sys-outline);
      stroke-width: 1.5;
    }

    .tf-editor-canvas__node:focus-visible .tf-editor-canvas__box,
    .tf-editor-canvas__node--selected .tf-editor-canvas__box {
      stroke: var(--mat-sys-primary);
      stroke-width: 3;
    }

    .tf-editor-canvas__node--invalid .tf-editor-canvas__box {
      stroke: var(--mat-sys-error);
    }

    .tf-editor-canvas__key {
      font: var(--mat-sys-label-large);
      fill: var(--mat-sys-on-surface);
    }

    .tf-editor-canvas__command {
      font: var(--mat-sys-label-small);
      font-family: var(--tf-mono-font, monospace);
      fill: var(--mat-sys-on-surface-variant);
    }

    .tf-editor-canvas__port {
      fill: var(--mat-sys-surface);
      stroke: var(--mat-sys-primary);
      stroke-width: 2;
      cursor: crosshair;
    }
  `,
})
export class EditorCanvas {
  readonly tasks = input.required<readonly EditorTask[]>();
  readonly edges = input.required<readonly EditorEdge[]>();
  readonly selection = input<EditorSelection | null>(null);
  readonly invalid = input<ReadonlySet<string>>(new Set());
  readonly choose = output<EditorSelection | null>();
  readonly connect = output<EditorEdge>();
  readonly moved = output();
  readonly remove = output();

  protected readonly width = NODE_WIDTH;
  protected readonly height = NODE_HEIGHT;
  private readonly canvas = viewChild.required<ElementRef<SVGSVGElement>>('canvas');
  private readonly document = inject(DOCUMENT);
  private gesture: Gesture | null = null;
  private fitted = false;

  private readonly content = computed((): ViewBox => {
    const tasks = this.tasks();
    if (tasks.length === 0) {
      return { x: 0, y: 0, width: MIN_WIDTH, height: MIN_HEIGHT };
    }
    const xs = tasks.map((task) => task.position().x);
    const ys = tasks.map((task) => task.position().y);
    const x = Math.min(...xs) - MARGIN;
    const y = Math.min(...ys) - MARGIN;
    return {
      x,
      y,
      width: Math.max(Math.max(...xs) + NODE_WIDTH + MARGIN - x, MIN_WIDTH),
      height: Math.max(Math.max(...ys) + NODE_HEIGHT + MARGIN - y, MIN_HEIGHT),
    };
  });
  private readonly viewBox = linkedSignal<ViewBox>(() => ({
    x: 0,
    y: 0,
    width: MIN_WIDTH,
    height: MIN_HEIGHT,
  }));
  protected readonly viewBoxAttr = computed(() => {
    const box = this.viewBox();
    return `${String(box.x)} ${String(box.y)} ${String(box.width)} ${String(box.height)}`;
  });

  protected readonly hovered = signal<string | null>(null);
  private readonly active = computed(() => {
    const hovered = this.hovered();
    if (hovered !== null) {
      return hovered;
    }
    const selection = this.selection();
    return selection?.kind === 'task' ? selection.id : null;
  });

  protected readonly edgeViews = computed(() => {
    const byId = new Map(this.tasks().map((task) => [task.id, task]));
    const edges = this.edges().filter((edge) => byId.has(edge.parent) && byId.has(edge.child));
    const sameOrder = (a: readonly string[], b: readonly string[]): boolean =>
      a.length === b.length && a.every((id, index) => id === b[index]);
    const orderBy = (ids: readonly string[]): Signal<readonly string[]> =>
      computed(
        () =>
          [...ids].sort(
            (left, right) =>
              (byId.get(left)?.position().y ?? 0) - (byId.get(right)?.position().y ?? 0) ||
              left.localeCompare(right),
          ),
        { equal: sameOrder },
      );
    const outgoing = new Map<string, Signal<readonly string[]>>();
    const incoming = new Map<string, Signal<readonly string[]>>();
    for (const task of byId.keys()) {
      outgoing.set(
        task,
        orderBy(edges.filter((edge) => edge.parent === task).map((edge) => edge.child)),
      );
      incoming.set(
        task,
        orderBy(edges.filter((edge) => edge.child === task).map((edge) => edge.parent)),
      );
    }
    return edges.map((edge) => {
      const parent = byId.get(edge.parent);
      const child = byId.get(edge.child);
      const out = outgoing.get(edge.parent);
      const into = incoming.get(edge.child);
      return {
        id: `${edge.parent}>${edge.child}`,
        parent: edge.parent,
        child: edge.child,
        path: computed(() => {
          if (
            parent === undefined ||
            child === undefined ||
            out === undefined ||
            into === undefined
          ) {
            return '';
          }
          const siblings = out();
          const coParents = into();
          return edgePath(
            parent.position(),
            child.position(),
            { index: siblings.indexOf(edge.child), count: siblings.length },
            { index: coParents.indexOf(edge.parent), count: coParents.length },
          );
        }),
      };
    });
  });

  protected edgeTone(parent: string, child: string): 'active' | 'dim' | null {
    const active = this.active();
    if (active === null) {
      return null;
    }
    return active === parent || active === child ? 'active' : 'dim';
  }

  protected isEdgeSelected(parent: string, child: string): boolean {
    const selection = this.selection();
    return selection?.kind === 'edge' && selection.parent === parent && selection.child === child;
  }

  protected readonly pending = signal<{
    readonly path: string;
    readonly x: number;
    readonly y: number;
    readonly problem: string | null;
  } | null>(null);

  constructor() {
    afterRenderEffect(() => {
      const svg = this.canvas().nativeElement;
      if (this.fitted || svg.clientWidth === 0) {
        return;
      }
      this.fitted = true;
      this.viewBox.set(this.content());
    });
  }

  fitToContent(): void {
    this.viewBox.set(this.content());
  }

  visibleCenter(): NodePosition {
    const box = this.viewBox();
    return {
      x: box.x + box.width / 2 - NODE_WIDTH / 2,
      y: box.y + box.height / 2 - NODE_HEIGHT / 2,
    };
  }

  protected transformOf(task: EditorTask): string {
    const position = task.position();
    return `translate(${String(position.x)} ${String(position.y)})`;
  }

  protected label(text: string): string {
    return nodeLabel(text.split('\n')[0] ?? '');
  }

  protected readonly band = signal<ViewBox | null>(null);
  private readonly selectedSet = computed(() => new Set(selectedIds(this.selection())));

  protected isSelected(id: string): boolean {
    return this.selectedSet().has(id);
  }

  protected keyOnCanvas(event: KeyboardEvent): void {
    if (isCtrlShortcut(event, 'a')) {
      event.preventDefault();
      this.choose.emit(selectionOf(this.tasks().map((task) => task.id)));
      return;
    }
    if (event.key === 'Escape' && this.selection() !== null) {
      this.choose.emit(null);
      return;
    }
    if ((event.key === 'Delete' || event.key === 'Backspace') && this.selection() !== null) {
      event.preventDefault();
      this.remove.emit();
    }
  }

  protected selectEdge(parent: string, child: string): void {
    this.choose.emit({ kind: 'edge', parent, child });
  }

  protected zoom(event: WheelEvent): void {
    event.preventDefault();
    const svg = this.canvas().nativeElement;
    const point = this.toGraph(event.clientX, event.clientY);
    const viewport = { width: Math.max(svg.clientWidth, 1), height: Math.max(svg.clientHeight, 1) };
    this.viewBox.update((box) =>
      zoomAround(box, wheelFactor(event), point.x, point.y, this.content(), viewport),
    );
  }

  protected startPan(event: PointerEvent): void {
    if (event.button !== 0) {
      return;
    }
    if (event.shiftKey) {
      const start = this.toGraph(event.clientX, event.clientY);
      this.gesture = { kind: 'band', start };
      this.canvas().nativeElement.setPointerCapture(event.pointerId);
      this.band.set({ x: start.x, y: start.y, width: 0, height: 0 });
      return;
    }
    this.gesture = {
      kind: 'pan',
      x: event.clientX,
      y: event.clientY,
      box: this.viewBox(),
      moved: false,
    };
  }

  protected startDrag(event: PointerEvent, task: EditorTask): void {
    event.stopPropagation();
    if (event.button !== 0) {
      return;
    }
    const toggle = withModifier(event);
    const selected = this.selectedSet();
    const group =
      !toggle && selected.has(task.id) && selected.size > 1
        ? this.tasks().filter((other) => selected.has(other.id))
        : [task];
    this.gesture = {
      kind: 'drag',
      task,
      group: group.map((member) => ({ task: member, from: member.position() })),
      start: this.toGraph(event.clientX, event.clientY),
      toggle,
      moved: false,
    };
  }

  protected startConnect(event: PointerEvent, task: EditorTask): void {
    event.stopPropagation();
    if (event.button !== 0) {
      return;
    }
    this.gesture = { kind: 'connect', parent: task.id };
    this.canvas().nativeElement.setPointerCapture(event.pointerId);
    this.updatePending(event);
  }

  protected move(event: PointerEvent): void {
    const gesture = this.gesture;
    if (gesture === null) {
      return;
    }
    const svg = this.canvas().nativeElement;
    if (gesture.kind === 'connect') {
      this.updatePending(event);
      return;
    }
    if (gesture.kind === 'band') {
      const point = this.toGraph(event.clientX, event.clientY);
      this.band.set({
        x: Math.min(gesture.start.x, point.x),
        y: Math.min(gesture.start.y, point.y),
        width: Math.abs(point.x - gesture.start.x),
        height: Math.abs(point.y - gesture.start.y),
      });
      return;
    }
    if (gesture.kind === 'pan') {
      const dx = event.clientX - gesture.x;
      const dy = event.clientY - gesture.y;
      if (!gesture.moved && Math.hypot(dx, dy) < CLICK_SLOP) {
        return;
      }
      if (!gesture.moved) {
        gesture.moved = true;
        svg.setPointerCapture(event.pointerId);
      }
      const scale = gesture.box.width / Math.max(svg.clientWidth, 1);
      this.viewBox.set({
        ...gesture.box,
        x: gesture.box.x - dx * scale,
        y: gesture.box.y - dy * scale,
      });
      return;
    }
    const point = this.toGraph(event.clientX, event.clientY);
    const dx = point.x - gesture.start.x;
    const dy = point.y - gesture.start.y;
    const scale = this.viewBox().width / Math.max(svg.clientWidth, 1);
    if (!gesture.moved && Math.hypot(dx, dy) < CLICK_SLOP * scale) {
      return;
    }
    if (!gesture.moved) {
      gesture.moved = true;
      svg.setPointerCapture(event.pointerId);
    }
    let changed = false;
    for (const member of gesture.group) {
      const next = { x: snap(member.from.x + dx), y: snap(member.from.y + dy) };
      const current = member.task.position();
      if (next.x !== current.x || next.y !== current.y) {
        member.task.position.set(next);
        changed = true;
      }
    }
    if (changed) {
      this.moved.emit();
    }
  }

  protected end(event: PointerEvent): void {
    const gesture = this.gesture;
    this.gesture = null;
    const svg = this.canvas().nativeElement;
    if (svg.hasPointerCapture(event.pointerId)) {
      svg.releasePointerCapture(event.pointerId);
    }
    if (gesture === null) {
      return;
    }
    if (gesture.kind === 'connect') {
      this.pending.set(null);
      const child = this.taskAt(event.clientX, event.clientY);
      if (child !== null && edgeProblem(this.edges(), gesture.parent, child) === null) {
        this.connect.emit({ parent: gesture.parent, child });
      }
      return;
    }
    if (gesture.kind === 'band') {
      const box = this.band();
      this.band.set(null);
      if (box !== null) {
        this.choose.emit(
          selectionOf(
            this.tasks()
              .filter((task) => {
                const { x, y } = task.position();
                return (
                  x < box.x + box.width &&
                  x + NODE_WIDTH > box.x &&
                  y < box.y + box.height &&
                  y + NODE_HEIGHT > box.y
                );
              })
              .map((task) => task.id),
          ),
        );
      }
      return;
    }
    if (gesture.kind === 'drag' && !gesture.moved) {
      if (gesture.toggle) {
        const ids = selectedIds(this.selection());
        this.choose.emit(
          selectionOf(
            ids.includes(gesture.task.id)
              ? ids.filter((id) => id !== gesture.task.id)
              : [...ids, gesture.task.id],
          ),
        );
      } else {
        this.choose.emit({ kind: 'task', id: gesture.task.id });
      }
      return;
    }
    if (gesture.kind === 'pan' && !gesture.moved) {
      this.choose.emit(null);
    }
  }

  protected cancel(): void {
    this.gesture = null;
    this.pending.set(null);
    this.band.set(null);
  }

  protected keyOnNode(event: KeyboardEvent, task: EditorTask): void {
    const step = event.shiftKey ? KEY_STEP_FAST : KEY_STEP;
    const moves: Record<string, NodePosition> = {
      ArrowLeft: { x: -step, y: 0 },
      ArrowRight: { x: step, y: 0 },
      ArrowUp: { x: 0, y: -step },
      ArrowDown: { x: 0, y: step },
    };
    const delta = moves[event.key];
    const selected = this.selectedSet();
    const inGroup = selected.has(task.id) && selected.size > 1;
    if (delta !== undefined) {
      event.preventDefault();
      const group = inGroup ? this.tasks().filter((other) => selected.has(other.id)) : [task];
      for (const member of group) {
        member.position.update((position) => ({
          x: position.x + delta.x,
          y: position.y + delta.y,
        }));
      }
      this.moved.emit();
      return;
    }
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      this.choose.emit({ kind: 'task', id: task.id });
      return;
    }
    if (event.key === 'Delete' || event.key === 'Backspace') {
      event.preventDefault();
      event.stopPropagation();
      if (!inGroup) {
        this.choose.emit({ kind: 'task', id: task.id });
      }
      this.remove.emit();
    }
  }

  private updatePending(event: PointerEvent): void {
    const gesture = this.gesture;
    if (gesture?.kind !== 'connect') {
      return;
    }
    const parent = this.tasks().find((task) => task.id === gesture.parent);
    if (parent === undefined) {
      return;
    }
    const point = this.toGraph(event.clientX, event.clientY);
    const target = this.taskAt(event.clientX, event.clientY);
    const problem = target === null ? null : edgeProblem(this.edges(), gesture.parent, target);
    const start = parent.position();
    this.pending.set({
      path: `M${String(start.x + NODE_WIDTH)} ${String(start.y + NODE_HEIGHT / 2)} L${String(point.x)} ${String(point.y)}`,
      x: point.x,
      y: point.y,
      problem: problem === null ? null : EDGE_PROBLEM_TEXT[problem],
    });
  }

  private taskAt(clientX: number, clientY: number): string | null {
    const element = this.document.elementFromPoint(clientX, clientY);
    return element?.closest('[data-task]')?.getAttribute('data-task') ?? null;
  }

  private toGraph(clientX: number, clientY: number): NodePosition {
    const svg = this.canvas().nativeElement;
    const matrix = svg.getScreenCTM();
    if (matrix === null) {
      const box = this.viewBox();
      return { x: box.x + box.width / 2, y: box.y + box.height / 2 };
    }
    const point = new DOMPoint(clientX, clientY).matrixTransform(matrix.inverse());
    return { x: point.x, y: point.y };
  }
}
