import type { ParamMap, Params } from '@angular/router';
import type { Job, JobStatus } from '@entities/job/model/job';
import { MAX_TAGS, isValidTag, normalizeTag } from '@entities/job/model/job-tags';
import { JOB_STATUS_VIEWS } from '@entities/job/ui/job-status-chip';

export const PAGE_SIZES = [25, 50, 100, 200] as const;
export type PageSize = (typeof PAGE_SIZES)[number];
export const DEFAULT_PAGE_SIZE: PageSize = 50;
export const MAX_SEARCH_LENGTH = 200;

const STATUS_ORDER = Object.keys(JOB_STATUS_VIEWS) as JobStatus[];

export interface JobListFilter {
  readonly statuses: readonly JobStatus[];
  readonly q: string;
  readonly tags: readonly string[];
  readonly createdFrom: string | null;
  readonly createdTo: string | null;
  readonly withTasks: boolean;
}

export interface JobListQuery extends JobListFilter {
  readonly limit: PageSize;
  readonly after: string | null;
}

export interface JobListHistoryState {
  readonly cursors?: readonly (string | null)[];
}

export const NO_FILTER: JobListFilter = {
  statuses: [],
  q: '',
  tags: [],
  createdFrom: null,
  createdTo: null,
  withTasks: false,
};

export const DEFAULT_QUERY: JobListQuery = { ...NO_FILTER, limit: DEFAULT_PAGE_SIZE, after: null };

export function matchesFilter(statuses: readonly JobStatus[], status: JobStatus): boolean {
  return statuses.length === 0 || statuses.includes(status);
}

export function matchesJob(filter: JobListFilter, job: Job): boolean {
  if (!filter.withTasks && job.runId !== null) {
    return false;
  }
  if (!matchesFilter(filter.statuses, job.status)) {
    return false;
  }
  if (filter.tags.some((tag) => !job.tags.includes(tag))) {
    return false;
  }
  if (filter.q !== '') {
    const needle = filter.q.toLowerCase();
    if (
      !job.command.toLowerCase().includes(needle) &&
      !(job.name ?? '').toLowerCase().includes(needle)
    ) {
      return false;
    }
  }
  const created = Date.parse(job.createdAt);
  if (filter.createdFrom !== null && created < Date.parse(filter.createdFrom)) {
    return false;
  }
  return filter.createdTo === null || created < Date.parse(filter.createdTo);
}

export function hasFilter(filter: JobListFilter): boolean {
  return (
    filter.statuses.length > 0 ||
    filter.q !== '' ||
    filter.tags.length > 0 ||
    filter.createdFrom !== null ||
    filter.createdTo !== null
  );
}

function isJobStatus(value: string): value is JobStatus {
  return Object.hasOwn(JOB_STATUS_VIEWS, value);
}

function isPageSize(value: number): value is PageSize {
  return (PAGE_SIZES as readonly number[]).includes(value);
}

function instant(value: string | null): string | null {
  if (value === null || value === '') {
    return null;
  }
  const ms = Date.parse(value);
  return Number.isNaN(ms) ? null : new Date(ms).toISOString();
}

export function sortStatuses(statuses: Iterable<JobStatus>): readonly JobStatus[] {
  const set = new Set(statuses);
  return STATUS_ORDER.filter((status) => set.has(status));
}

export function parseJobListQuery(params: ParamMap): JobListQuery {
  const limit = Number(params.get('limit'));
  const after = params.get('after');
  const tags = [...new Set(params.getAll('tag').map(normalizeTag).filter(isValidTag))];
  let createdFrom = instant(params.get('createdFrom'));
  let createdTo = instant(params.get('createdTo'));
  if (createdFrom !== null && createdTo !== null && createdFrom >= createdTo) {
    createdFrom = null;
    createdTo = null;
  }
  return {
    statuses: sortStatuses(params.getAll('status').filter(isJobStatus)),
    q: (params.get('q') ?? '').slice(0, MAX_SEARCH_LENGTH),
    tags: tags.slice(0, MAX_TAGS),
    createdFrom,
    createdTo,
    withTasks: params.get('tasks') === '1',
    limit: isPageSize(limit) ? limit : DEFAULT_PAGE_SIZE,
    after: after === null || after === '' ? null : after,
  };
}

export function toQueryParams(query: JobListQuery): Params {
  return {
    q: query.q === '' ? undefined : query.q,
    status: query.statuses.length === 0 ? undefined : [...query.statuses],
    tag: query.tags.length === 0 ? undefined : [...query.tags],
    createdFrom: query.createdFrom ?? undefined,
    createdTo: query.createdTo ?? undefined,
    tasks: query.withTasks ? 1 : undefined,
    limit: query.limit === DEFAULT_PAGE_SIZE ? undefined : query.limit,
    after: query.after ?? undefined,
  };
}

function sameList<T>(a: readonly T[], b: readonly T[]): boolean {
  return a.length === b.length && a.every((value, index) => value === b[index]);
}

export function sameFilter(a: JobListFilter, b: JobListFilter): boolean {
  return (
    sameList(a.statuses, b.statuses) &&
    a.q === b.q &&
    sameList(a.tags, b.tags) &&
    a.createdFrom === b.createdFrom &&
    a.createdTo === b.createdTo &&
    a.withTasks === b.withTasks
  );
}

export function sameQuery(a: JobListQuery, b: JobListQuery): boolean {
  return sameFilter(a, b) && a.limit === b.limit && a.after === b.after;
}

export function cursorsFrom(state: unknown): readonly (string | null)[] {
  const cursors: unknown = (state as JobListHistoryState | null | undefined)?.cursors;
  return Array.isArray(cursors)
    ? cursors.filter(
        (cursor): cursor is string | null => cursor === null || typeof cursor === 'string',
      )
    : [];
}
