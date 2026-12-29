import { resource } from '@entities/resource/testing/resource-fixtures';
import { jobInputViews, jobOutputViews, sameInputs, sameOutputs } from './job-resources';

describe('job resources', () => {
  it('keeps the parent of an input and drops an unknown parent status', () => {
    const views = jobInputViews([
      {
        path: 'inputs/a/x',
        resourceId: null,
        parentKey: 'a',
        output: 'x',
        parentStatus: 'exploded',
        resource: null,
      },
      {
        path: 'inputs/data',
        resourceId: 'r',
        parentKey: null,
        output: null,
        parentStatus: null,
        resource: resource('r'),
      },
    ]);

    expect(views[0]).toEqual({
      path: 'inputs/a/x',
      parent: { key: 'a', output: 'x', status: null },
      resource: null,
    });
    expect(views[1]?.parent).toBeNull();
    expect(views[1]?.resource).toEqual({
      id: 'r',
      name: 'r.bin',
      fileCount: 1,
      status: 'ready',
      size: 1024,
    });
  });

  it('treats equal content as the same so the card keeps its blocks', () => {
    const outputs = () =>
      jobOutputViews([
        { name: 'dist', path: 'dist', resource: resource('r', { status: 'pending', size: null }) },
      ]);
    const inputs = () =>
      jobInputViews([
        {
          path: 'p',
          resourceId: 'r',
          parentKey: null,
          output: null,
          parentStatus: null,
          resource: resource('r'),
        },
      ]);

    expect(sameOutputs(outputs(), outputs())).toBe(true);
    expect(sameInputs(inputs(), inputs())).toBe(true);
    expect(
      sameOutputs(
        outputs(),
        jobOutputViews([{ name: 'dist', path: 'dist', resource: resource('r') }]),
      ),
    ).toBe(false);
    expect(sameInputs(inputs(), [])).toBe(false);
  });
});
