import { baseName, firstFileConflict, pathProblem, pathsOverlap } from './resource-paths';

describe('resource paths', () => {
  it('accepts relative paths and names what is wrong otherwise', () => {
    expect(
      ['inputs/data.csv', '', 'x'.repeat(256), '/abs', 'a\\b', 'a//b', './a', 'a/../b'].map(
        pathProblem,
      ),
    ).toEqual([
      null,
      'empty',
      'tooLong',
      'notRelative',
      'notRelative',
      'badSegment',
      'badSegment',
      'badSegment',
    ]);
  });

  it('treats a path and anything under it as overlapping, siblings as not', () => {
    expect([
      pathsOverlap('dist', 'dist'),
      pathsOverlap('dist', 'dist/app'),
      pathsOverlap('dist', 'distro'),
    ]).toEqual([true, true, false]);
    expect(baseName('out/report.txt')).toBe('report.txt');
  });

  it('finds a file listed twice or a file where a directory is', () => {
    expect([
      firstFileConflict(['inputs/a', 'inputs/site/index.html']),
      firstFileConflict(['inputs/a', 'inputs/a']),
      firstFileConflict(['inputs/x/y', 'inputs/x']),
      firstFileConflict(['inputs/ab', 'inputs/a/b']),
    ]).toEqual([null, 'inputs/a', 'inputs/x', null]);
  });
});
