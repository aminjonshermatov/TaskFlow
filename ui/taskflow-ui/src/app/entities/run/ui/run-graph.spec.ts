import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { RunTask } from '../model/run';
import type { RunLayout } from '../model/run-layout';
import type { TriggerRule } from '../model/run';
import {
  LABEL_MAX,
  MAX_PIXELS_PER_UNIT,
  RunGraph,
  READABLE_PIXELS_PER_UNIT,
  ZOOM_ANIMATION_MS,
  blendBoxes,
  easeOut,
  initialView,
  MAX_FIT_PIXELS_PER_UNIT,
  nodeLabel,
  pixelsPerUnit,
  wheelFactor,
  zoomAround,
} from './run-graph';
import { TRIGGER_RULE_SHORT, TRIGGER_RULE_TEXT } from './run-task-deps';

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
    [rules]="rules()"
    [statusByJob]="statuses()"
    [selectedJobId]="selected()"
    [fullscreen]="fullscreen()"
    (selectJob)="picked.push($event)"
    (toggleFullscreen)="toggles = toggles + 1"
  />`,
})
class Host {
  readonly layout = LAYOUT;
  readonly names = NAMES;
  readonly rules = signal<ReadonlyMap<string, TriggerRule>>(new Map());
  readonly statuses = signal(
    new Map<string, RunTask['status']>([
      ['a', 'succeeded'],
      ['b', 'blocked'],
    ]),
  );
  readonly selected = signal<string | null>(null);
  readonly fullscreen = signal(false);
  readonly picked: string[] = [];
  toggles = 0;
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
    const svg = element.querySelector<SVGSVGElement>('.tf-run-graph__canvas');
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

  it('adds a non-default trigger rule to the status line and the tooltip', async () => {
    const { fixture, nodes } = render();
    fixture.componentRef.instance.rules.set(new Map([['b', 'all_done']]));
    await fixture.whenStable();

    expect(nodes()[1]?.querySelector('.tf-run-graph__status')?.textContent).toContain(
      TRIGGER_RULE_SHORT.all_done,
    );
    expect(nodes()[1]?.getAttribute('aria-label')).toContain(TRIGGER_RULE_TEXT.all_done);
    expect(nodes()[0]?.querySelector('.tf-run-graph__status')?.textContent).not.toContain(
      TRIGGER_RULE_SHORT.all_success,
    );
  });

  it('shortens long names', () => {
    expect(Array.from(nodeLabel('x'.repeat(LABEL_MAX + 5)))).toHaveLength(LABEL_MAX);
  });

  it('zooms a big graph until nodes are readable, not just a few times past the fit', () => {
    const full = { x: 0, y: 0, width: 10_000, height: 1_000 };
    const viewport = { width: 1_000, height: 500 };
    let box = full;
    for (let i = 0; i < 50; i++) {
      box = zoomAround(box, 1 / 1.5, 5_000, 500, full, viewport);
    }

    expect(pixelsPerUnit(full, viewport)).toBeCloseTo(0.1);
    expect(pixelsPerUnit(box, viewport)).toBeCloseTo(MAX_PIXELS_PER_UNIT);
    for (let i = 0; i < 50; i++) {
      box = zoomAround(box, 1.5, 5_000, 500, full, viewport);
    }
    expect(pixelsPerUnit(box, viewport)).toBeCloseTo(0.05);
  });

  it('zooms around the given point and lets a small graph grow to fit the view', () => {
    const full = { x: 0, y: 0, width: 100, height: 100 };
    const viewport = { width: 100, height: 100 };

    expect(zoomAround(full, 0.5, 50, 50, full, viewport)).toEqual({
      x: 25,
      y: 25,
      width: 50,
      height: 50,
    });
    const small = { x: 0, y: 0, width: 10, height: 10 };
    expect(zoomAround(small, 0.5, 0, 0, small, viewport)).toBe(small);
  });

  it('turns wheel deltas into a bounded zoom factor', () => {
    expect(wheelFactor({ deltaY: 100, deltaMode: 0 })).toBeGreaterThan(1);
    expect(wheelFactor({ deltaY: -100, deltaMode: 0 })).toBeLessThan(1);
    expect(wheelFactor({ deltaY: 3, deltaMode: 1 })).toBeCloseTo(
      wheelFactor({ deltaY: 48, deltaMode: 0 }),
    );
    expect(wheelFactor({ deltaY: 100_000, deltaMode: 0 })).toBe(2);
  });

  function reducedMotion(matches: boolean): void {
    vi.spyOn(window, 'matchMedia').mockReturnValue({ matches } as MediaQueryList);
  }

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('zooms with the buttons, fits back and asks for full screen', async () => {
    reducedMotion(true);
    const { fixture, element } = render();
    const svg = (): SVGSVGElement | null =>
      element.querySelector<SVGSVGElement>('.tf-run-graph__canvas');
    const button = (name: string) =>
      element.querySelector<HTMLButtonElement>(`.tf-run-graph__${name}`);
    const fitted = svg()?.getAttribute('viewBox');

    button('zoom-in')?.click();
    await fixture.whenStable();
    expect(svg()?.getAttribute('viewBox')).not.toBe(fitted);

    button('fit')?.click();
    await fixture.whenStable();
    expect(svg()?.getAttribute('viewBox')).toBe(fitted);

    button('fullscreen')?.click();
    fixture.componentInstance.fullscreen.set(true);
    await fixture.whenStable();
    expect(fixture.componentInstance.toggles).toBe(1);
    expect(button('fullscreen')?.getAttribute('aria-pressed')).toBe('true');
  });

  it('glides to the new view box over a few frames unless motion is reduced', () => {
    reducedMotion(false);
    vi.useFakeTimers({ toFake: ['requestAnimationFrame', 'cancelAnimationFrame', 'performance'] });
    try {
      const { fixture, element } = render();
      const canvas = (): string | null | undefined =>
        element.querySelector('.tf-run-graph__canvas')?.getAttribute('viewBox');
      const fitted = canvas();

      element.querySelector<HTMLButtonElement>('.tf-run-graph__zoom-in')?.click();
      vi.advanceTimersByTime(ZOOM_ANIMATION_MS / 2);
      fixture.detectChanges();
      const halfway = canvas();
      vi.advanceTimersByTime(ZOOM_ANIMATION_MS);
      fixture.detectChanges();
      const done = canvas();
      vi.advanceTimersByTime(ZOOM_ANIMATION_MS);
      fixture.detectChanges();

      expect(halfway).not.toBe(fitted);
      expect(done).not.toBe(halfway);
      expect(canvas()).toBe(done);
    } finally {
      vi.useRealTimers();
    }
  });

  it('opens a graph that fits readably as a whole and a huge one at a readable scale by its first node', () => {
    const viewport = { width: 1_000, height: 600 };
    const fits = { x: 0, y: 0, width: 1_500, height: 700 };
    expect(initialView(fits, viewport, LAYOUT)).toBe(fits);

    const tiny = { x: 0, y: 0, width: 208, height: 76 };
    const centered = initialView(tiny, viewport, LAYOUT);
    expect(pixelsPerUnit(centered, viewport)).toBe(MAX_FIT_PIXELS_PER_UNIT);
    expect(centered.x + centered.width / 2).toBe(104);
    expect(centered.y + centered.height / 2).toBe(38);

    const huge = { x: 0, y: 0, width: 2_000, height: 40_000 };
    const layout: RunLayout = {
      ...LAYOUT,
      nodes: [
        { jobId: 'b', x: 240, y: 100 },
        { jobId: 'a', x: 16, y: 20_000 },
      ],
    };
    const view = initialView(huge, viewport, layout);
    expect(pixelsPerUnit(view, viewport)).toBe(READABLE_PIXELS_PER_UNIT);
    expect(view.x).toBeLessThan(16);
    expect(view.y).toBeLessThan(20_000);
    expect(view.y + view.height).toBeGreaterThan(20_044);
  });

  it('eases out and blends view boxes', () => {
    expect(easeOut(0)).toBe(0);
    expect(easeOut(1)).toBe(1);
    expect(easeOut(0.5)).toBeGreaterThan(0.5);
    expect(
      blendBoxes(
        { x: 0, y: 0, width: 10, height: 10 },
        { x: 10, y: 10, width: 20, height: 20 },
        0.5,
      ),
    ).toEqual({ x: 5, y: 5, width: 15, height: 15 });
  });
});
