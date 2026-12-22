import { Injectable, inject } from '@angular/core';
import { EVENT_STREAM, type EventStreamMessages } from '@core/api/sse-streams';
import { FRAME_SCHEDULER, bufferPerFrame } from '@core/rx/buffer-per-frame';
import { SseClient, type SseNotification } from '@core/sse/sse-client';
import { type Observable, defer, filter, map, retry, share, timer } from 'rxjs';
import type { JobUpdate } from '../model/job';
import { JobsStore } from './jobs.store';

export const EVENT_STREAM_CLOSE_DELAY_MS = 2_000;
export const EVENT_STREAM_RECONNECT_DELAY_MS = 5_000;

export interface JobEventBatch {
  readonly opened: boolean;
  readonly updates: readonly JobUpdate[];
  readonly unknown: readonly JobUpdate[];
}

@Injectable({ providedIn: 'root' })
export class JobEvents {
  private readonly store = inject(JobsStore);
  private readonly sse = inject(SseClient);
  private readonly frame = inject(FRAME_SCHEDULER);

  readonly batches$: Observable<JobEventBatch> = defer(() => this.sse.connect(EVENT_STREAM)).pipe(
    retry({ delay: () => timer(EVENT_STREAM_RECONNECT_DELAY_MS) }),
    bufferPerFrame(this.frame),
    map((notifications) => this.apply(notifications)),
    share({ resetOnRefCountZero: () => timer(EVENT_STREAM_CLOSE_DELAY_MS) }),
  );

  readonly updates$: Observable<readonly JobUpdate[]> = this.batches$.pipe(
    map((batch) => batch.updates),
    filter((updates) => updates.length > 0),
  );

  readonly unknownJobs$: Observable<readonly JobUpdate[]> = this.batches$.pipe(
    map((batch) => batch.unknown),
    filter((unknown) => unknown.length > 0),
  );

  readonly reconnected$: Observable<void> = this.batches$.pipe(
    filter((batch) => batch.opened),
    map(() => undefined),
  );

  private apply(notifications: readonly SseNotification<EventStreamMessages>[]): JobEventBatch {
    const updates = notifications.flatMap((notification) =>
      notification.type === 'message' ? [notification.data] : [],
    );
    return {
      opened: notifications.some((notification) => notification.type === 'open'),
      updates,
      unknown: updates.length > 0 ? this.store.applyUpdates(updates) : [],
    };
  }
}
