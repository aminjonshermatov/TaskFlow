import type { Template, TemplateSummary } from '../model/template';

export const TEMPLATE_ID = '0194f3a2-0000-7000-8000-0000000000d1';

export function templateFixture(overrides: Partial<Template> = {}): Template {
  return {
    id: TEMPLATE_ID,
    name: 'deploy',
    description: 'Build and ship',
    latestVersion: 2,
    createdAt: '2026-12-30T10:00:00Z',
    updatedAt: '2026-12-30T11:00:00Z',
    version: {
      version: 2,
      createdAt: '2026-12-30T11:00:00Z',
      note: 'second',
      params: [
        { name: 'env', required: true, description: 'Where to ship' },
        { name: 'branch', default: 'main' },
      ],
      layout: { build: { x: 0, y: 0 }, ship: { x: 240, y: 0 } },
      definition: {
        tasks: [
          { key: 'build', command: 'make', timeoutSeconds: 60 },
          {
            key: 'ship',
            command: 'echo "$TASKFLOW_PARAM_env"',
            timeoutSeconds: 60,
            dependsOn: ['build'],
          },
        ],
      },
    },
    ...overrides,
  };
}

export function templateSummary(id: string, name: string): TemplateSummary {
  return {
    id,
    name,
    description: null,
    latestVersion: 1,
    taskCount: 2,
    updatedAt: '2026-12-30T11:00:00Z',
  };
}
