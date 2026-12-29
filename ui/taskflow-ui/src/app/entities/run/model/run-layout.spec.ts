import { NODE_HEIGHT, NODE_WIDTH, fromElk, layoutRequest, pathOf } from './run-layout';

describe('run layout', () => {
  it('asks elk for one fixed-size node per task and one edge per known pair', () => {
    const request = layoutRequest({
      tasks: [
        {
          jobId: 'a',
          key: 'fetch',
          name: 'fetch',
          status: 'succeeded',
          triggerRule: 'all_success',
          currentAttempt: 1,
          reopens: 0,
          outputs: [],
        },
        {
          jobId: 'b',
          key: 'build',
          name: 'build',
          status: 'blocked',
          triggerRule: 'all_success',
          currentAttempt: 0,
          reopens: 0,
          outputs: [],
        },
      ],
      edges: [
        ['fetch', 'build'],
        ['fetch', 'missing'],
      ],
    });

    expect(request.children).toEqual([
      { id: 'a', width: NODE_WIDTH, height: NODE_HEIGHT },
      { id: 'b', width: NODE_WIDTH, height: NODE_HEIGHT },
    ]);
    expect(request.edges).toEqual([{ id: 'a>b', sources: ['a'], targets: ['b'] }]);
    expect(request.layoutOptions?.['elk.algorithm']).toBe('layered');
  });

  it('turns elk sections into SVG paths and skips edges without a route', () => {
    const layout = fromElk({
      id: 'run',
      width: 400,
      height: 120,
      children: [{ id: 'a', x: 16, y: 16 }],
      edges: [
        {
          id: 'a>b',
          sources: ['a'],
          targets: ['b'],
          sections: [
            {
              id: 's',
              startPoint: { x: 1, y: 2 },
              bendPoints: [{ x: 3, y: 2 }],
              endPoint: { x: 3, y: 4 },
            },
          ],
        },
        { id: 'c>d', sources: ['c'], targets: ['d'] },
      ],
    });

    expect(layout).toEqual({
      width: 400,
      height: 120,
      nodes: [{ jobId: 'a', x: 16, y: 16 }],
      edges: [{ id: 'a>b', path: 'M1 2 L3 2 L3 4' }],
    });
    expect(pathOf([])).toBe('');
  });
});
