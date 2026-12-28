import { Injectable, inject } from '@angular/core';
import type { RunUpdatedHttpResponse } from '@core/api/generated/models/run-updated-http-response';
import { EVENT_STREAM, type EventStreamMessages } from '@core/api/sse-streams';
import { FRAME_SCHEDULER, bufferPerFrame } from '@core/rx/buffer-per-frame';
import { SseClient, type SseNotification } from '@core/sse/sse-client';
import {
  EMPTY,
  type Observable,
  concat,
  defer,
  filter,
  finalize,
  map,
  of,
  retry,
  share,
  tap,
  timer,
} from 'rxjs';
import type { JobUpdate } from '../model/job';
import { JobsStore } from './jobs.store';

export const EVENT_STREAM_CLOSE_DELAY_MS = 2_000;
export const EVENT_STREAM_RECONNECT_DELAY_MS = 5_000;

export type RunUpdate = RunUpdatedHttpResponse;

export interface JobEventBatch {
  readonly opened: boolean;
  readonly updates: readonly JobUpdate[];
  readonly unknown: readonly JobUpdate[];
  readonly runs: readonly RunUpdate[];
}

@Injectable({ providedIn: 'root' })
export class JobEvents {
  private readonly store = inject(JobsStore);
  private readonly sse = inject(SseClient);
  private readonly frame = inject(FRAME_SCHEDULER);
  private connected = false;

  readonly batches$: Observable<JobEventBatch> = defer(() => this.sse.connect(EVENT_STREAM)).pipe(
    tap({
      error: () => {
        this.connected = false;
      },
    }),
    retry({ delay: () => timer(EVENT_STREAM_RECONNECT_DELAY_MS) }),
    finalize(() => {
      this.connected = false;
    }),
    bufferPerFrame(this.frame),
    map((notifications) => this.apply(notifications)),
    share({ resetOnRefCountZero: () => timer(EVENT_STREAM_CLOSE_DELAY_MS) }),
  );

  readonly updates$: Observable<readonly JobUpdate[]> = this.batches$.pipe(
    map((batch) => batch.updates),
    filter((updates) => updates.length > 0),
  );

  readonly runUpdates$: Observable<readonly RunUpdate[]> = this.batches$.pipe(
    map((batch) => batch.runs),
    filter((runs) => runs.length > 0),
  );

  readonly unknownJobs$: Observable<readonly JobUpdate[]> = this.batches$.pipe(
    map((batch) => batch.unknown),
    filter((unknown) => unknown.length > 0),
  );

  readonly opened$: Observable<void> = defer(() =>
    concat(
      this.connected ? of(undefined) : EMPTY,
      this.batches$.pipe(
        filter((batch) => batch.opened),
        map(() => undefined),
      ),
    ),
  );

  private apply(notifications: readonly SseNotification<EventStreamMessages>[]): JobEventBatch {
    for (const notification of notifications) {
      if (notification.type === 'open') {
        this.connected = true;
      } else if (notification.type === 'reconnecting') {
        this.connected = false;
      }
    }
    const updates: JobUpdate[] = [];
    const runs: RunUpdate[] = [];
    for (const notification of notifications) {
      if (notification.type !== 'message') {
        continue;
      }
      if (notification.event === 'job-updated') {
        updates.push(notification.data);
      } else {
        runs.push(notification.data);
      }
    }
    return {
      opened: notifications.some((notification) => notification.type === 'open'),
      updates,
      unknown: updates.length > 0 ? this.store.applyUpdates(updates) : [],
      runs,
    };
  }
}
