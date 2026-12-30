import { Injector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { defaultJobSpecDraft } from '@entities/job/model/job-spec';
import { NAME_MAX_LENGTH } from '@entities/job/model/job-tags';
import {
  type EditorGraph,
  type EditorTask,
  TASK_KEY_MAX,
  TASK_KEY_PATTERN,
  newTask,
  toDefinition,
} from './editor-model';
import { TaskClipboard, copiedKey, copiedName, copyTasks, pasteTasks } from './task-clipboard';

const OPTIONS = { nameSuffix: ' (copy)', offset: 24 };

describe('task clipboard', () => {
  let injector: Injector;
  let build: EditorTask;
  let test: EditorTask;
  let ship: EditorTask;
  let graph: EditorGraph;

  beforeEach(() => {
    injector = TestBed.inject(Injector);
    build = newTask(injector, { key: 'build', position: { x: 0, y: 0 } });
    test = newTask(injector, {
      key: 'test',
      rule: 'all_done',
      parentOutputs: ['build'],
      position: { x: 160, y: 80 },
      draft: {
        ...defaultJobSpecDraft('make test'),
        name: 'Tests',
        tags: ['ci'],
        memoryMiB: 2048,
        params: [{ name: 'env', value: 'prod' }],
      },
    });
    ship = newTask(injector, { key: 'ship', position: { x: 320, y: 0 } });
    graph = {
      tasks: [build, test, ship],
      edges: [
        { parent: build.id, child: test.id },
        { parent: test.id, child: ship.id },
      ],
    };
  });

  const merged = (added: EditorGraph): EditorGraph => ({
    tasks: [...graph.tasks, ...added.tasks],
    edges: [...graph.edges, ...added.edges],
  });

  it('copies all data of a task and its parents, but not its children', () => {
    const added = pasteTasks(injector, graph, copyTasks(graph, [test.id]), OPTIONS);

    const tasks = toDefinition(merged(added)).tasks;
    const original = tasks.find((task) => task.key === 'test');
    expect(tasks.find((task) => task.key === 'test-copy')).toEqual({
      ...original,
      key: 'test-copy',
      name: 'Tests (copy)',
    });
    expect(tasks.find((task) => task.key === 'ship')?.dependsOn).toEqual(['test']);
    expect(added.tasks[0]?.position()).toEqual({ x: 184, y: 104 });
  });

  it('links the copies of a group to each other', () => {
    const added = pasteTasks(injector, graph, copyTasks(graph, [build.id, test.id]), OPTIONS);

    const copy = toDefinition(merged(added)).tasks.find((task) => task.key === 'test-copy');
    expect(copy?.dependsOn).toEqual(['build-copy']);
    expect(copy?.parentOutputs).toEqual(['build-copy']);
  });

  it('drops parents that the target graph does not have', () => {
    const other: EditorGraph = { tasks: [], edges: [] };
    const added = pasteTasks(injector, other, copyTasks(graph, [test.id]), OPTIONS);

    expect(added.edges).toEqual([]);
    expect(added.tasks[0]?.parentOutputs()).toBe('none');
  });

  it('keeps what was copied when the original changes later', () => {
    const copied = copyTasks(graph, [test.id]);
    test.draft.update((draft) => ({ ...draft, command: 'changed' }));

    const added = pasteTasks(injector, graph, copied, OPTIONS);

    expect(added.tasks[0]?.draft().command).toBe('make test');
    expect(added.tasks[0]?.draft().params).not.toBe(test.draft().params);
  });

  it('finds a free valid key', () => {
    expect(copiedKey('build', new Set(['build']))).toBe('build-copy');
    expect(copiedKey('build-copy', new Set(['build', 'build-copy']))).toBe('build-copy-2');
    const long = copiedKey('a'.repeat(TASK_KEY_MAX), new Set());
    expect(long).toMatch(TASK_KEY_PATTERN);
    expect(long.endsWith('-copy')).toBe(true);
  });

  it('marks the name once, keeps it within the limit and leaves an empty one empty', () => {
    expect(copiedName('Build', ' (copy)')).toBe('Build (copy)');
    expect(copiedName('Build (copy)', ' (copy)')).toBe('Build (copy)');
    expect(copiedName('', ' (copy)')).toBe('');
    expect(copiedName('a'.repeat(NAME_MAX_LENGTH), ' (copy)')).toHaveLength(NAME_MAX_LENGTH);
  });

  it('moves every next paste further and starts over after a copy', () => {
    const clipboard = TestBed.inject(TaskClipboard);
    const pastedX = (): number | undefined =>
      clipboard.paste(injector, graph, '')?.tasks[0]?.position().x;
    expect(pastedX()).toBeUndefined();

    clipboard.copy(graph, [build.id]);
    expect([pastedX(), pastedX()]).toEqual([24, 48]);
    clipboard.copy(graph, [build.id]);
    expect(pastedX()).toBe(24);
  });
});
