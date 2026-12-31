import type { JobHttpResponse } from '@core/api/generated/models/job-http-response';

export type JobPriority = JobHttpResponse['priority'];

export const JOB_PRIORITIES = ['low', 'normal', 'high'] as const satisfies readonly JobPriority[];

export const PRIORITY_TEXT: Readonly<Record<JobPriority, string>> = {
  low: $localize`:@@priority.low:низкий`,
  normal: $localize`:@@priority.normal:обычный`,
  high: $localize`:@@priority.high:высокий`,
};
