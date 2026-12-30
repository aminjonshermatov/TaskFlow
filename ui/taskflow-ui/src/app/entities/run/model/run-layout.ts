import type { ElkExtendedEdge, ElkNode } from 'elkjs/lib/elk-api';
import type { Run } from './run';

export const NODE_WIDTH = 176;
export const NODE_HEIGHT = 44;

export interface LayoutPoint {
  readonly x: number;
  readonly y: number;
}

export interface LayoutNode {
  readonly jobId: string;
  readonly x: number;
  readonly y: number;
}

export interface LayoutEdge {
  readonly id: string;
  readonly path: string;
}

export interface RunLayout {
  readonly width: number;
  readonly height: number;
  readonly nodes: readonly LayoutNode[];
  readonly edges: readonly LayoutEdge[];
}

const LAYOUT_OPTIONS: Record<string, string> = {
  'elk.algorithm': 'layered',
  'elk.direction': 'RIGHT',
  'elk.edgeRouting': 'ORTHOGONAL',
  'elk.layered.spacing.nodeNodeBetweenLayers': '56',
  'elk.spacing.nodeNode': '20',
  'elk.padding': '[top=16,left=16,bottom=16,right=16]',
};

export type LayoutTask = Pick<Run['tasks'][number], 'key' | 'jobId'>;

export interface LayoutGraph<T extends LayoutTask = LayoutTask> {
  readonly tasks: readonly T[];
  readonly edges: readonly (readonly string[])[];
}

export function layoutRequest<T extends LayoutTask>(run: LayoutGraph<T>): ElkNode {
  const idByKey = new Map(run.tasks.map((task) => [task.key, task.jobId]));
  const edges: ElkExtendedEdge[] = [];
  for (const [parent, child] of run.edges) {
    if (parent === undefined || child === undefined) {
      continue;
    }
    const source = idByKey.get(parent);
    const target = idByKey.get(child);
    if (source !== undefined && target !== undefined) {
      edges.push({ id: `${source}>${target}`, sources: [source], targets: [target] });
    }
  }
  return {
    id: 'run',
    layoutOptions: LAYOUT_OPTIONS,
    children: run.tasks.map((task) => ({ id: task.jobId, width: NODE_WIDTH, height: NODE_HEIGHT })),
    edges,
  };
}

export function fromElk(result: ElkNode): RunLayout {
  const nodes = (result.children ?? []).map((node) => ({
    jobId: node.id,
    x: node.x ?? 0,
    y: node.y ?? 0,
  }));
  const edges = (result.edges ?? []).flatMap((edge) => {
    const section = edge.sections?.[0];
    if (section === undefined) {
      return [];
    }
    return [
      {
        id: edge.id,
        path: pathOf([section.startPoint, ...(section.bendPoints ?? []), section.endPoint]),
      },
    ];
  });
  return { width: result.width ?? 0, height: result.height ?? 0, nodes, edges };
}

export function pathOf(points: readonly LayoutPoint[]): string {
  return points
    .map((point, index) => `${index === 0 ? 'M' : 'L'}${String(point.x)} ${String(point.y)}`)
    .join(' ');
}

const POSITION_PADDING = 16;

export interface PlacedNode {
  readonly id: string;
  readonly x: number;
  readonly y: number;
}

const SLOT_MARGIN = 8;
const MIN_PULL = 40;

export function slotY(top: number, index: number, count: number): number {
  if (count <= 1) {
    return top + NODE_HEIGHT / 2;
  }
  const span = NODE_HEIGHT - 2 * SLOT_MARGIN;
  return top + SLOT_MARGIN + (span * index) / (count - 1);
}

export function edgePath(
  from: LayoutPoint,
  to: LayoutPoint,
  out: { readonly index: number; readonly count: number } = { index: 0, count: 1 },
  into: { readonly index: number; readonly count: number } = { index: 0, count: 1 },
): string {
  const start = { x: from.x + NODE_WIDTH, y: slotY(from.y, out.index, out.count) };
  const end = { x: to.x, y: slotY(to.y, into.index, into.count) };
  const pull = Math.max(MIN_PULL, Math.abs(end.x - start.x) / 2);
  return `M${String(start.x)} ${String(start.y)} C${String(start.x + pull)} ${String(start.y)} ${String(end.x - pull)} ${String(end.y)} ${String(end.x)} ${String(end.y)}`;
}

export function edgeSlots(
  edges: readonly (readonly [string, string])[],
  yOf: (id: string) => number,
): ReadonlyMap<
  string,
  {
    readonly out: { index: number; count: number };
    readonly into: { index: number; count: number };
  }
> {
  const outgoing = new Map<string, string[]>();
  const incoming = new Map<string, string[]>();
  for (const [parent, child] of edges) {
    outgoing.set(parent, [...(outgoing.get(parent) ?? []), child]);
    incoming.set(child, [...(incoming.get(child) ?? []), parent]);
  }
  const order = (ids: readonly string[]): string[] =>
    [...ids].sort((a, b) => yOf(a) - yOf(b) || a.localeCompare(b));
  const slots = new Map<
    string,
    { out: { index: number; count: number }; into: { index: number; count: number } }
  >();
  for (const [parent, child] of edges) {
    const siblings = order(outgoing.get(parent) ?? []);
    const coParents = order(incoming.get(child) ?? []);
    slots.set(`${parent}>${child}`, {
      out: { index: siblings.indexOf(child), count: siblings.length },
      into: { index: coParents.indexOf(parent), count: coParents.length },
    });
  }
  return slots;
}

export function layoutFromPositions(
  nodes: readonly PlacedNode[],
  edges: readonly (readonly [string, string])[],
): RunLayout {
  const minX = Math.min(0, ...nodes.map((node) => node.x - POSITION_PADDING));
  const minY = Math.min(0, ...nodes.map((node) => node.y - POSITION_PADDING));
  const placed = nodes.map((node) => ({ jobId: node.id, x: node.x - minX, y: node.y - minY }));
  const byId = new Map(placed.map((node) => [node.jobId, node]));
  const slots = edgeSlots(edges, (id) => byId.get(id)?.y ?? 0);
  const layoutEdges = edges.flatMap(([source, target]) => {
    const from = byId.get(source);
    const to = byId.get(target);
    const id = `${source}>${target}`;
    const slot = slots.get(id);
    return from === undefined || to === undefined
      ? []
      : [{ id, path: edgePath(from, to, slot?.out, slot?.into) }];
  });
  return {
    width: Math.max(0, ...placed.map((node) => node.x + NODE_WIDTH)) + POSITION_PADDING,
    height: Math.max(0, ...placed.map((node) => node.y + NODE_HEIGHT)) + POSITION_PADDING,
    nodes: placed,
    edges: layoutEdges,
  };
}
