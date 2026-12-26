import { fillPath } from './api-paths';
import { streamEvents } from './generated/fn/events/stream-events';
import { streamJobLogs } from './generated/fn/jobs/stream-job-logs';
import type { JobLogEndHttpResponse } from './generated/models/job-log-end-http-response';
import type { JobLogEventHttpResponse } from './generated/models/job-log-event-http-response';
import type { JobUpdatedHttpResponse } from './generated/models/job-updated-http-response';
import type { RunUpdatedHttpResponse } from './generated/models/run-updated-http-response';

export interface SseStreamSpec<M> {
  readonly path: string;
  readonly events: readonly (keyof M & string)[];
  readonly completeOn?: keyof M & string;
}

export interface EventStreamMessages {
  readonly 'job-updated': JobUpdatedHttpResponse;
  readonly 'run-updated': RunUpdatedHttpResponse;
}

export interface JobLogStreamMessages {
  readonly log: JobLogEventHttpResponse;
  readonly end: JobLogEndHttpResponse;
}

export const EVENT_STREAM: SseStreamSpec<EventStreamMessages> = {
  path: streamEvents.PATH,
  events: ['job-updated', 'run-updated'],
};

export function jobLogStream(jobId: string): SseStreamSpec<JobLogStreamMessages> {
  return {
    path: fillPath(streamJobLogs.PATH, { jobId }),
    events: ['log', 'end'],
    completeOn: 'end',
  };
}
