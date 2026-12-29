import { inject } from '@angular/core';
import type { PrepareSource } from '@entities/resource/data/prepare-protocol';
import {
  ResourceUploader,
  type UploadProgress,
  uploadUserError,
} from '@entities/resource/data/resource-uploader';
import type { UserError } from '@shared/ui/error-text';
import {
  patchState,
  signalStore,
  withHooks,
  withMethods,
  withProps,
  withState,
} from '@ngrx/signals';
import { Subject, type Subscription, asyncScheduler, filter, tap, throttleTime } from 'rxjs';

export const UPLOAD_PROGRESS_INTERVAL_MS = 100;

export type UploadPhase = 'preparing' | 'uploading' | 'checking' | 'failed';

export interface Upload {
  readonly id: string;
  readonly name: string;
  readonly fileCount: number;
  readonly phase: UploadPhase;
  readonly percent: number;
  readonly error: UserError | null;
}

interface UploadsState {
  readonly uploads: readonly Upload[];
}

let nextUploadId = 0;

export const UploadsStore = signalStore(
  { providedIn: 'root' },
  withState<UploadsState>({ uploads: [] }),
  withProps(() => {
    const uploaded = new Subject<void>();
    return { _uploaded: uploaded, uploaded$: uploaded.asObservable() };
  }),
  withMethods((store) => {
    const uploader = inject(ResourceUploader);
    const running = new Map<string, Subscription>();
    const update = (id: string, change: Partial<Upload>): void => {
      patchState(store, {
        uploads: store
          .uploads()
          .map((upload) => (upload.id === id ? { ...upload, ...change } : upload)),
      });
    };
    const drop = (id: string): void => {
      running.get(id)?.unsubscribe();
      running.delete(id);
      patchState(store, { uploads: store.uploads().filter((upload) => upload.id !== id) });
    };
    return {
      start(source: PrepareSource, ttlDays: number): void {
        const id = `upload-${String(++nextUploadId)}`;
        patchState(store, {
          uploads: [
            ...store.uploads(),
            {
              id,
              name: source.name,
              fileCount: source.files.length,
              phase: 'preparing',
              percent: 0,
              error: null,
            },
          ],
        });
        const subscription = uploader
          .upload(source, ttlDays)
          .pipe(
            tap((progress) => {
              if (progress.phase === 'checking') {
                update(id, { phase: 'checking', percent: 100 });
              }
            }),
            filter(
              (progress): progress is Extract<UploadProgress, { loaded: number }> =>
                progress.phase === 'preparing' || progress.phase === 'uploading',
            ),
            throttleTime(UPLOAD_PROGRESS_INTERVAL_MS, asyncScheduler, {
              leading: true,
              trailing: true,
            }),
          )
          .subscribe({
            next: (progress) => {
              update(id, {
                phase: progress.phase,
                percent:
                  progress.total === 0
                    ? 100
                    : Math.min(100, Math.floor((progress.loaded / progress.total) * 100)),
              });
            },
            complete: () => {
              running.delete(id);
              drop(id);
              store._uploaded.next();
            },
            error: (error: unknown) => {
              running.delete(id);
              update(id, { phase: 'failed', error: uploadUserError(error) });
            },
          });
        running.set(id, subscription);
      },
      cancel: drop,
      dismiss: drop,
      _stopAll(): void {
        for (const subscription of running.values()) {
          subscription.unsubscribe();
        }
        running.clear();
      },
    };
  }),
  withHooks({
    onDestroy(store) {
      store._stopAll();
    },
  }),
);
