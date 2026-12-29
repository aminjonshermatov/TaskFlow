import type { Resource, ResourceKind, ResourceStatus } from '@entities/resource/model/resource';
import { resourceKind, resourceStatus } from '@entities/resource/model/resource';

export type ResourceCreatorView =
  | { readonly kind: 'user' }
  | {
      readonly kind: 'job';
      readonly jobId: string;
      readonly output: string | null;
      readonly attempt: number | null;
    };

export interface ResourceRow {
  readonly id: string;
  readonly name: string;
  readonly kind: ResourceKind;
  readonly status: ResourceStatus;
  readonly size: number | null;
  readonly creator: ResourceCreatorView;
  readonly createdAt: string;
  readonly expiresAt: string;
  readonly downloadUrl: string | null;
  readonly deleting: boolean;
}

export function resourceRow(
  resource: Resource,
  contentUrl: (id: string) => string,
  deleting: ReadonlySet<string>,
): ResourceRow {
  const status = resourceStatus(resource);
  const { createdBy } = resource;
  return {
    id: resource.id,
    name: resource.name,
    kind: resourceKind(resource),
    status,
    size: resource.size,
    creator:
      createdBy.kind === 'job' && createdBy.jobId !== null
        ? {
            kind: 'job',
            jobId: createdBy.jobId,
            output: createdBy.output,
            attempt: createdBy.attempt,
          }
        : { kind: 'user' },
    createdAt: resource.createdAt,
    expiresAt: resource.expiresAt,
    downloadUrl: status === 'ready' ? contentUrl(resource.id) : null,
    deleting: deleting.has(resource.id),
  };
}
