import type { JobInputHttpResponse } from '@core/api/generated/models/job-input-http-response';
import type { JobOutputHttpResponse } from '@core/api/generated/models/job-output-http-response';
import {
  type Resource,
  type ResourceKind,
  type ResourceStatus,
  resourceKind,
  resourceStatus,
} from '@entities/resource/model/resource';
import { type JobStatus, isJobStatus } from './job';

export interface ResourceSummary {
  readonly id: string;
  readonly name: string;
  readonly kind: ResourceKind;
  readonly status: ResourceStatus;
  readonly size: number | null;
}

export interface JobInputView {
  readonly path: string;
  readonly parent: {
    readonly key: string;
    readonly output: string;
    readonly status: JobStatus | null;
  } | null;
  readonly resource: ResourceSummary | null;
}

export interface JobOutputView {
  readonly name: string;
  readonly path: string;
  readonly resource: ResourceSummary | null;
}

function summary(resource: Resource | null | undefined): ResourceSummary | null {
  return resource === null || resource === undefined
    ? null
    : {
        id: resource.id,
        name: resource.name,
        kind: resourceKind(resource),
        status: resourceStatus(resource),
        size: resource.size,
      };
}

export function jobInputViews(
  inputs: readonly JobInputHttpResponse[] | null | undefined,
): readonly JobInputView[] {
  return (inputs ?? []).map((input) => ({
    path: input.path,
    parent:
      input.parentKey === null
        ? null
        : {
            key: input.parentKey,
            output: input.output ?? '',
            status:
              input.parentStatus !== null && isJobStatus(input.parentStatus)
                ? input.parentStatus
                : null,
          },
    resource: summary(input.resource),
  }));
}

export function jobOutputViews(
  outputs: readonly JobOutputHttpResponse[] | null | undefined,
): readonly JobOutputView[] {
  return (outputs ?? []).map((output) => ({
    name: output.name,
    path: output.path,
    resource: summary(output.resource),
  }));
}

function sameSummary(a: ResourceSummary | null, b: ResourceSummary | null): boolean {
  if (a === null || b === null) {
    return a === b;
  }
  return (
    a.id === b.id &&
    a.status === b.status &&
    a.size === b.size &&
    a.name === b.name &&
    a.kind === b.kind
  );
}

function sameInput(a: JobInputView, b: JobInputView | undefined): boolean {
  if (b === undefined) {
    return false;
  }
  return (
    a.path === b.path &&
    a.parent?.key === b.parent?.key &&
    a.parent?.output === b.parent?.output &&
    a.parent?.status === b.parent?.status &&
    sameSummary(a.resource, b.resource)
  );
}

function sameOutput(a: JobOutputView, b: JobOutputView | undefined): boolean {
  if (b === undefined) {
    return false;
  }
  return a.name === b.name && a.path === b.path && sameSummary(a.resource, b.resource);
}

export function sameInputs(a: readonly JobInputView[], b: readonly JobInputView[]): boolean {
  return a.length === b.length && a.every((input, index) => sameInput(input, b[index]));
}

export function sameOutputs(a: readonly JobOutputView[], b: readonly JobOutputView[]): boolean {
  return a.length === b.length && a.every((output, index) => sameOutput(output, b[index]));
}
