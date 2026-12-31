import { Injector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { TemplateVersion } from '@entities/template/model/template';
import {
  edgeProblem,
  fromVersion,
  keyProblem,
  newTask,
  nextKey,
  paramsFromVersion,
  toDefinition,
  toLayout,
  toParams,
} from './editor-model';

const VERSION: TemplateVersion = {
  version: 3,
  createdAt: '2026-12-30T10:00:00Z',
  note: null,
  params: [
    { name: 'env', required: true, description: 'Where to ship' },
    { name: 'branch', default: 'main' },
  ],
  layout: { build: { x: 8, y: 16 }, ship: { x: 240, y: 16 } },
  definition: {
    tasks: [
      {
        key: 'build',
        command: 'make',
        timeoutSeconds: 120,
        memoryMiB: 2048,
        cpuMillis: 2500,
        params: { target: 'all' },
        outputs: [{ name: 'dist', path: 'dist' }],
        retry: { maxAttempts: 1, retryOn: [], backoffSeconds: 0 },
      },
      {
        key: 'ship',
        command: 'echo "$TASKFLOW_PARAM_env"',
        timeoutSeconds: 60,
        dependsOn: ['build'],
        triggerRule: 'all_done',
        parentOutputs: 'none',
        retry: { maxAttempts: 1, retryOn: [], backoffSeconds: 0 },
      },
    ],
  },
};

describe('editor model', () => {
  let injector: Injector;

  beforeEach(() => {
    injector = TestBed.inject(Injector);
  });

  it('turns a version into editor tasks and back without losing anything', () => {
    const graph = fromVersion(injector, VERSION);

    const definition = toDefinition(graph);

    expect(definition.tasks.map((task) => task.key)).toEqual(['build', 'ship']);
    expect(definition.tasks[1]).toMatchObject({
      command: 'echo "$TASKFLOW_PARAM_env"',
      dependsOn: ['build'],
      triggerRule: 'all_done',
      parentOutputs: 'none',
      timeoutSeconds: 60,
    });
    expect(definition.tasks[0]).toMatchObject({
      outputs: [{ name: 'dist', path: 'dist' }],
      memoryMiB: 2048,
      cpuMillis: 2500,
      params: { target: 'all' },
    });
    expect(definition.tasks[0]).not.toHaveProperty('triggerRule');
    expect(definition.tasks[0]).not.toHaveProperty('dependsOn');
    expect(definition.tasks.every((task) => !Object.hasOwn(task, 'startAt'))).toBe(true);
    expect(toLayout(graph)).toEqual({ build: { x: 8, y: 16 }, ship: { x: 240, y: 16 } });
    expect(toParams(paramsFromVersion(VERSION.params))).toEqual([
      { name: 'env', description: 'Where to ship', required: true },
      { name: 'branch', default: 'main' },
    ]);
  });

  it('keeps a task without its own priority on the priority of the run', () => {
    const [build, ship] = VERSION.definition.tasks;
    if (build === undefined || ship === undefined) {
      throw new Error('the fixture has two tasks');
    }
    const graph = fromVersion(injector, {
      ...VERSION,
      definition: { priority: 'high', tasks: [{ ...build, priority: 'normal' }, ship] },
    });
    const added = newTask(injector, { key: 'task-3', position: { x: 0, y: 0 } });

    const definition = toDefinition({ ...graph, tasks: [...graph.tasks, added] }, 'high');

    expect(definition.priority).toBe('high');
    expect(definition.tasks.map((task) => task.priority)).toEqual(['normal', undefined, undefined]);
    expect(toDefinition(graph)).not.toHaveProperty('priority');
  });

  it('refuses a self edge, a duplicate and an edge that closes a cycle', () => {
    const edges = [
      { parent: 'a', child: 'b' },
      { parent: 'b', child: 'c' },
    ];

    expect(edgeProblem(edges, 'a', 'a')).toBe('self');
    expect(edgeProblem(edges, 'a', 'b')).toBe('duplicate');
    expect(edgeProblem(edges, 'c', 'a')).toBe('cycle');
    expect(edgeProblem(edges, 'a', 'c')).toBeNull();
  });

  it('checks keys and picks a free one for a new task', () => {
    const one = newTask(injector, { key: 'task-1', position: { x: 3, y: 13 } });
    const two = newTask(injector, { key: 'task-1', position: { x: 0, y: 0 } });
    const bad = newTask(injector, { key: 'Build!', position: { x: 0, y: 0 } });

    expect(one.position()).toEqual({ x: 0, y: 16 });
    expect(keyProblem([one, two], two)).toBe('duplicate');
    expect(keyProblem([one, bad], bad)).toBe('pattern');
    expect(nextKey([one, bad])).toBe('task-3');
  });
});
