import { NODE_HEIGHT, NODE_WIDTH } from '@entities/run/model/run-layout';
import { type TemplateVersion, hasFullLayout, paramDefaults, versionLayout } from './template';

function version(layout: TemplateVersion['layout']): TemplateVersion {
  return {
    version: 1,
    createdAt: '2026-12-30T10:00:00Z',
    note: null,
    params: [],
    layout,
    definition: {
      tasks: [
        { key: 'build', command: 'make', timeoutSeconds: 60 },
        { key: 'test', command: 'make test', timeoutSeconds: 60, dependsOn: ['build'] },
      ],
    },
  };
}

describe('template model', () => {
  it('lays a version out by its stored positions and routes edges between them', () => {
    const layout = versionLayout(
      version({ build: { x: 0, y: 0 }, test: { x: 240, y: 80 } }),
      (key) => `id-${key}`,
    );

    expect(layout?.nodes.map((node) => [node.jobId, node.x, node.y])).toEqual([
      ['id-build', 16, 16],
      ['id-test', 256, 96],
    ]);
    expect(layout?.edges).toEqual([
      {
        id: 'id-build>id-test',
        path: `M${String(16 + NODE_WIDTH)} ${String(16 + NODE_HEIGHT / 2)} L224 ${String(16 + NODE_HEIGHT / 2)} L224 ${String(96 + NODE_HEIGHT / 2)} L256 ${String(96 + NODE_HEIGHT / 2)}`,
      },
    ]);
    expect(layout?.width).toBe(256 + NODE_WIDTH + 16);
  });

  it('falls back to automatic layout when a task has no position', () => {
    const partial = version({ build: { x: 0, y: 0 } });

    expect(hasFullLayout(partial)).toBe(false);
    expect(versionLayout(partial)).toBeNull();
  });

  it('collects parameter defaults', () => {
    expect(
      paramDefaults([
        { name: 'env', required: true },
        { name: 'branch', default: 'main' },
        { name: 'tag', default: null },
      ]),
    ).toEqual({ branch: 'main' });
  });
});
