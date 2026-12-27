import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { RunTask } from '../model/run';
import type { RunLayout } from '../model/run-layout';
import { LABEL_MAX, RunGraph, nodeLabel, zoomAround } from './run-graph';

const NAMES: ReadonlyMap<string, string> = new Map([
  ['a', 'fetch'],
  ['b', 'build'],
]);

const LAYOUT: RunLayout = {
  width: 400,
  height: 100,
  nodes: [
    { jobId: 'a', x: 16, y: 16 },
    { jobId: 'b', x: 240, y: 16 },
  ],
  edges: [{ id: 'a>b', path: 'M192 38 L240 38' }],
};

@Component({
  imports: [RunGraph],
  template: `<tf-run-graph
    [layout]="layout"
    [names]="names"
    [statusByJob]="statuses()"
    [selectedJobId]="selected()"
    (selectJob)="picked.push($event)"
  />`,
})
class Host {
  readonly layout = LAYOUT;
  readonly names = NAMES;
  readonly statuses = signal(
    new Map<string, RunTask['status']>([
      ['a', 'succeeded'],
      ['b', 'blocked'],
    ]),
  );
  readonly selected = signal<string | null>(null);
  readonly picked: string[] = [];
}

describe('RunGraph', () => {
  function render() {
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const nodes = () => Array.from(element.querySelectorAll<SVGGElement>('[role="button"]'));
    return { fixture, element, nodes };
  }

  it('draws a node per task with its status modifier and an edge per pair', () => {
    const { element, nodes } = render();

    expect(nodes().map((node) => node.getAttribute('class'))).toEqual([
      'tf-run-graph__node tf-run-graph__node--succeeded',
      'tf-run-graph__node tf-run-graph__node--blocked',
    ]);
    expect(nodes()[1]?.getAttribute('aria-label')).toBe('build');
    expect(element.querySelectorAll('.tf-run-graph__edge')).toHaveLength(1);
  });

  it('changes only the class of the node whose status changed', async () => {
    const { fixture, nodes } = render();
    const before = nodes();

    fixture.componentInstance.statuses.set(
      new Map([
        ['a', 'succeeded'],
        ['b', 'running'],
      ]),
    );
    await fixture.whenStable();

    expect(nodes()).toEqual(before);
    expect(nodes()[1]?.getAttribute('class')).toBe(
      'tf-run-graph__node tf-run-graph__node--running',
    );
    expect(nodes()[0]?.getAttribute('class')).toBe(
      'tf-run-graph__node tf-run-graph__node--succeeded',
    );
  });

  it('selects a node by click and by keyboard and marks the selected one', async () => {
    const { fixture, nodes } = render();

    nodes()[0]?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    nodes()[1]?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    fixture.componentInstance.selected.set('b');
    await fixture.whenStable();

    expect(fixture.componentInstance.picked).toEqual(['a', 'b']);
    expect(nodes()[1]?.getAttribute('aria-pressed')).toBe('true');
    expect(nodes()[1]?.getAttribute('class')).toContain('tf-run-graph__node--selected');
  });

  it('does not swallow a node click after a drag that ended off the nodes', () => {
    const { fixture, element, nodes } = render();
    const svg = element.querySelector('svg');
    if (svg === null) {
      throw new Error('no svg');
    }
    svg.setPointerCapture = vi.fn();
    svg.releasePointerCapture = vi.fn();
    const pointer = (type: string, x: number) =>
      new PointerEvent(type, { bubbles: true, button: 0, clientX: x, clientY: 0, pointerId: 1 });

    svg.dispatchEvent(pointer('pointerdown', 0));
    svg.dispatchEvent(pointer('pointermove', 50));
    svg.dispatchEvent(pointer('pointerup', 50));
    svg.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    nodes()[0]?.dispatchEvent(pointer('pointerdown', 10));
    nodes()[0]?.dispatchEvent(pointer('pointerup', 10));
    nodes()[0]?.dispatchEvent(new MouseEvent('click', { bubbles: true }));

    expect(fixture.componentInstance.picked).toEqual(['a']);
  });

  it('shortens long names and keeps zoom within bounds', () => {
    expect(Array.from(nodeLabel('x'.repeat(LABEL_MAX + 5)))).toHaveLength(LABEL_MAX);
    const full = { x: 0, y: 0, width: 100, height: 100 };

    expect(zoomAround(full, 0.5, 50, 50, full)).toEqual({ x: 25, y: 25, width: 50, height: 50 });
    expect(zoomAround({ x: 0, y: 0, width: 20, height: 20 }, 0.5, 0, 0, full)).toEqual({
      x: 0,
      y: 0,
      width: 20,
      height: 20,
    });
  });
});
