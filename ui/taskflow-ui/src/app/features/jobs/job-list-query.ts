import type { ParamMap, Params } from '@angular/router';
import type { JobStatus } from '@entities/job/model/job';
import { JOB_STATUS_VIEWS } from '@entities/job/ui/job-status-chip';

export const PAGE_SIZES = [25, 50, 100, 200] as const;
export type PageSize = (typeof PAGE_SIZES)[number];
export const DEFAULT_PAGE_SIZE: PageSize = 50;

export interface JobListQuery {
  readonly status: JobStatus | null;
  readonly limit: PageSize;
  readonly after: string | null;
}

export interface JobListHistoryState {
  readonly cursors?: readonly (string | null)[];
}

export function outsideFilter(filter: JobStatus | null, status: JobStatus): boolean {
  return filter !== null && status !== filter;
}

function isJobStatus(value: string | null): value is JobStatus {
  return value !== null && Object.hasOwn(JOB_STATUS_VIEWS, value);
}

function isPageSize(value: number): value is PageSize {
  return (PAGE_SIZES as readonly number[]).includes(value);
}

export function parseJobListQuery(params: ParamMap): JobListQuery {
  const status = params.get('status');
  const limit = Number(params.get('limit'));
  const after = params.get('after');
  return {
    status: isJobStatus(status) ? status : null,
    limit: isPageSize(limit) ? limit : DEFAULT_PAGE_SIZE,
    after: after === null || after === '' ? null : after,
  };
}

export function toQueryParams(query: JobListQuery): Params {
  return {
    status: query.status ?? undefined,
    limit: query.limit === DEFAULT_PAGE_SIZE ? undefined : query.limit,
    after: query.after ?? undefined,
  };
}

export function sameQuery(a: JobListQuery, b: JobListQuery): boolean {
  return a.status === b.status && a.limit === b.limit && a.after === b.after;
}

export function cursorsFrom(state: unknown): readonly (string | null)[] {
  const cursors: unknown = (state as JobListHistoryState | null | undefined)?.cursors;
  return Array.isArray(cursors)
    ? cursors.filter(
        (cursor): cursor is string | null => cursor === null || typeof cursor === 'string',
      )
    : [];
}
