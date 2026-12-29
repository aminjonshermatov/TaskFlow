import type { ResourceHttpResponse } from '@core/api/generated/models/resource-http-response';

export type Resource = ResourceHttpResponse;

export type ResourceStatus = 'pending' | 'ready' | 'failed';

export type ResourceKind = 'file' | 'directory';

export type ResourceCreatorFilter = 'all' | 'user' | 'job';

export const RESOURCE_TTL_DAYS = { min: 1, max: 365, default: 7 } as const;

export const RESOURCE_MAX_SIZE_BYTES = 1024 * 1024 * 1024;

export const RESOURCE_NAME_MAX_LENGTH = 100;

export function resourceStatus(resource: Resource): ResourceStatus {
  return resource.status === 'ready' || resource.status === 'failed' ? resource.status : 'pending';
}

export function resourceKind(resource: Resource): ResourceKind {
  return resource.kind === 'directory' ? 'directory' : 'file';
}

export function isJobOutput(resource: Resource): boolean {
  return resource.createdBy.kind === 'job' && resource.createdBy.jobId !== null;
}
