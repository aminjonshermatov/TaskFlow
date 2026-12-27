import { convertToParamMap } from '@angular/router';
import { jobFixture } from '@entities/job/testing/job-fixtures';
import {
  DEFAULT_PAGE_SIZE,
  DEFAULT_QUERY,
  NO_FILTER,
  cursorsFrom,
  hasFilter,
  matchesJob,
  parseJobListQuery,
  sameQuery,
  toQueryParams,
} from './job-list-query';

describe('job list query', () => {
  it('reads every filter, page size and cursor from the URL', () => {
    expect(
      parseJobListQuery(
        convertToParamMap({
          status: ['failed', 'running'],
          q: 'backup',
          tag: ['Nightly', 'db'],
          createdFrom: '2026-12-01T00:00:00Z',
          createdTo: '2026-12-02T00:00:00+03:00',
          limit: '25',
          after: 'c1',
        }),
      ),
    ).toEqual({
      statuses: ['running', 'failed'],
      q: 'backup',
      tags: ['nightly', 'db'],
      createdFrom: '2026-12-01T00:00:00.000Z',
      createdTo: '2026-12-01T21:00:00.000Z',
      withTasks: false,
      limit: 25,
      after: 'c1',
    });
  });

  it('falls back to safe values for unknown input', () => {
    expect(
      parseJobListQuery(
        convertToParamMap({
          status: ['sleepy', 'running'],
          tag: ['-bad', 'ok', 'ok'],
          createdFrom: 'yesterday',
          limit: '7',
          after: '',
        }),
      ),
    ).toEqual({ ...DEFAULT_QUERY, statuses: ['running'], tags: ['ok'] });
  });

  it('drops a created range that ends before it starts', () => {
    const query = parseJobListQuery(
      convertToParamMap({ createdFrom: '2026-12-02T00:00:00Z', createdTo: '2026-12-01T00:00:00Z' }),
    );

    expect([query.createdFrom, query.createdTo]).toEqual([null, null]);
  });

  it('keeps defaults out of the URL and repeats list parameters', () => {
    expect(toQueryParams(DEFAULT_QUERY)).toEqual({
      q: undefined,
      status: undefined,
      tag: undefined,
      createdFrom: undefined,
      createdTo: undefined,
      limit: undefined,
      after: undefined,
    });
    expect(
      toQueryParams({ ...DEFAULT_QUERY, statuses: ['queued', 'running'], tags: ['a'] }),
    ).toMatchObject({
      status: ['queued', 'running'],
      tag: ['a'],
    });
  });

  it('compares queries by value', () => {
    expect(sameQuery(DEFAULT_QUERY, { ...DEFAULT_QUERY, tags: [] })).toBe(true);
    expect(sameQuery(DEFAULT_QUERY, { ...DEFAULT_QUERY, tags: ['a'] })).toBe(false);
    expect(hasFilter(NO_FILTER)).toBe(false);
    expect(hasFilter({ ...NO_FILTER, q: 'x' })).toBe(true);
  });

  it('matches a job by the same rules as the server', () => {
    const job = jobFixture({
      command: 'pg_dump db',
      name: 'Nightly Übersicht',
      tags: ['backup', 'nightly'],
      status: 'running',
      createdAt: '2026-12-01T10:00:00Z',
    });

    expect(matchesJob(NO_FILTER, job)).toBe(true);
    expect(matchesJob({ ...NO_FILTER, q: 'übersicht' }, job)).toBe(true);
    expect(matchesJob({ ...NO_FILTER, q: 'PG_DUMP' }, job)).toBe(true);
    expect(matchesJob({ ...NO_FILTER, q: 'restore' }, job)).toBe(false);
    expect(matchesJob({ ...NO_FILTER, tags: ['backup', 'nightly'] }, job)).toBe(true);
    expect(matchesJob({ ...NO_FILTER, tags: ['backup', 'weekly'] }, job)).toBe(false);
    expect(matchesJob({ ...NO_FILTER, statuses: ['failed', 'running'] }, job)).toBe(true);
    expect(matchesJob({ ...NO_FILTER, statuses: ['failed'] }, job)).toBe(false);
    expect(matchesJob({ ...NO_FILTER, createdFrom: '2026-12-01T10:00:00.000Z' }, job)).toBe(true);
    expect(matchesJob({ ...NO_FILTER, createdTo: '2026-12-01T10:00:00.000Z' }, job)).toBe(false);
  });

  it('reads the cursor stack from history state and tolerates anything else', () => {
    expect(cursorsFrom({ cursors: [null, 'c1'] })).toEqual([null, 'c1']);
    expect(cursorsFrom(null)).toEqual([]);
    expect(cursorsFrom({ navigationId: 3 })).toEqual([]);
  });

  it('uses the default page size for an unknown one', () => {
    expect(parseJobListQuery(convertToParamMap({ limit: '7' })).limit).toBe(DEFAULT_PAGE_SIZE);
  });

  it('hides tasks of runs unless asked and keeps the choice in the URL', () => {
    const task = jobFixture({ runId: 'run-1', taskKey: 'build' });
    const standalone = jobFixture();

    expect(matchesJob(NO_FILTER, task)).toBe(false);
    expect(matchesJob(NO_FILTER, standalone)).toBe(true);
    expect(matchesJob({ ...NO_FILTER, withTasks: true }, task)).toBe(true);
    expect(toQueryParams({ ...DEFAULT_QUERY, withTasks: true })).toMatchObject({ tasks: 1 });
    expect(toQueryParams(DEFAULT_QUERY)['tasks']).toBeUndefined();
    expect(parseJobListQuery(convertToParamMap({ tasks: '1' })).withTasks).toBe(true);
    expect(parseJobListQuery(convertToParamMap({})).withTasks).toBe(false);
  });
});
