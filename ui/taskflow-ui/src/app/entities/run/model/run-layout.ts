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

export function edgePath(from: LayoutPoint, to: LayoutPoint): string {
  const start = { x: from.x + NODE_WIDTH, y: from.y + NODE_HEIGHT / 2 };
  const end = { x: to.x, y: to.y + NODE_HEIGHT / 2 };
  if (end.x - start.x >= 2 * POSITION_PADDING) {
    const middle = (start.x + end.x) / 2;
    return pathOf([start, { x: middle, y: start.y }, { x: middle, y: end.y }, end]);
  }
  const out = start.x + POSITION_PADDING;
  const back = end.x - POSITION_PADDING;
  const between = (start.y + end.y) / 2;
  return pathOf([
    start,
    { x: out, y: start.y },
    { x: out, y: between },
    { x: back, y: between },
    { x: back, y: end.y },
    end,
  ]);
}

export function layoutFromPositions(
  nodes: readonly PlacedNode[],
  edges: readonly (readonly [string, string])[],
): RunLayout {
  const minX = Math.min(0, ...nodes.map((node) => node.x - POSITION_PADDING));
  const minY = Math.min(0, ...nodes.map((node) => node.y - POSITION_PADDING));
  const placed = nodes.map((node) => ({ jobId: node.id, x: node.x - minX, y: node.y - minY }));
  const byId = new Map(placed.map((node) => [node.jobId, node]));
  const layoutEdges = edges.flatMap(([source, target]) => {
    const from = byId.get(source);
    const to = byId.get(target);
    return from === undefined || to === undefined
      ? []
      : [{ id: `${source}>${target}`, path: edgePath(from, to) }];
  });
  return {
    width: Math.max(0, ...placed.map((node) => node.x + NODE_WIDTH)) + POSITION_PADDING,
    height: Math.max(0, ...placed.map((node) => node.y + NODE_HEIGHT)) + POSITION_PADDING,
    nodes: placed,
    edges: layoutEdges,
  };
}
