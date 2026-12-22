import { convertToParamMap } from '@angular/router';
import { DEFAULT_PAGE_SIZE, cursorsFrom, parseJobListQuery, toQueryParams } from './job-list-query';

describe('job list query', () => {
  it('reads status, page size and cursor from the URL', () => {
    expect(
      parseJobListQuery(convertToParamMap({ status: 'running', limit: '25', after: 'c1' })),
    ).toEqual({ status: 'running', limit: 25, after: 'c1' });
  });

  it('falls back to safe values for unknown input', () => {
    expect(
      parseJobListQuery(convertToParamMap({ status: 'sleepy', limit: '7', after: '' })),
    ).toEqual({ status: null, limit: DEFAULT_PAGE_SIZE, after: null });
  });

  it('keeps defaults out of the URL', () => {
    expect(toQueryParams({ status: null, limit: DEFAULT_PAGE_SIZE, after: null })).toEqual({
      status: undefined,
      limit: undefined,
      after: undefined,
    });
  });

  it('reads the cursor stack from history state and tolerates anything else', () => {
    expect(cursorsFrom({ cursors: [null, 'c1'] })).toEqual([null, 'c1']);
    expect(cursorsFrom(null)).toEqual([]);
    expect(cursorsFrom({ navigationId: 3 })).toEqual([]);
  });
});
