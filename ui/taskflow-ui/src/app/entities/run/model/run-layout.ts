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

export function layoutRequest(run: Pick<Run, 'tasks' | 'edges'>): ElkNode {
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
