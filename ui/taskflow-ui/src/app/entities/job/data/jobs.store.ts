import { patchState, signalStore, withMethods } from '@ngrx/signals';
import { removeEntities, setEntities, updateEntities, withEntities } from '@ngrx/signals/entities';
import {
  type Job,
  type JobUpdate,
  isAhead,
  isNotBehind,
  progressOf,
  progressOfUpdate,
} from '../model/job';

export const MAX_CACHED_JOBS = 2_000;

export const JobsStore = signalStore(
  { providedIn: 'root' },
  withEntities<Job>(),
  withMethods((store) => {
    const pins = new Map<string, number>();
    const recent = new Set<string>();

    const touch = (id: string): void => {
      recent.delete(id);
      recent.add(id);
    };

    const evict = (): void => {
      const excess = store.ids().length - MAX_CACHED_JOBS;
      if (excess <= 0) {
        return;
      }
      const map = store.entityMap();
      const victims: string[] = [];
      const ghosts: string[] = [];
      for (const id of recent) {
        if (victims.length === excess) {
          break;
        }
        if (map[id] === undefined) {
          ghosts.push(id);
        } else if (!pins.has(id)) {
          victims.push(id);
        }
      }
      for (const id of [...victims, ...ghosts]) {
        recent.delete(id);
      }
      if (victims.length > 0) {
        patchState(store, removeEntities(victims));
      }
    };

    return {
      byId(id: string): Job | undefined {
        return store.entityMap()[id];
      },

      byIds(ids: readonly string[]): readonly Job[] {
        const map = store.entityMap();
        return ids.flatMap((id) => {
          const job = map[id];
          return job === undefined ? [] : [job];
        });
      },

      upsert(jobs: readonly Job[]): void {
        const map = store.entityMap();
        const accepted = jobs.filter((job) => {
          const current = map[job.id];
          return current === undefined || isNotBehind(progressOf(job), progressOf(current));
        });
        for (const job of jobs) {
          touch(job.id);
        }
        if (accepted.length > 0) {
          patchState(store, setEntities(accepted));
        }
        evict();
      },

      applyUpdates(updates: readonly JobUpdate[]): readonly JobUpdate[] {
        const map = store.entityMap();
        const latest = new Map<string, JobUpdate>();
        const unknown: JobUpdate[] = [];
        for (const update of updates) {
          const current = map[update.jobId];
          if (current === undefined) {
            unknown.push(update);
            continue;
          }
          const accepted = latest.get(update.jobId);
          const base = accepted === undefined ? progressOf(current) : progressOfUpdate(accepted);
          if (isAhead(progressOfUpdate(update), base)) {
            latest.set(update.jobId, update);
          }
        }
        if (latest.size > 0) {
          patchState(
            store,
            updateEntities({
              ids: [...latest.keys()],
              changes: (job) => {
                const update = latest.get(job.id);
                if (update === undefined) {
                  return {};
                }
                const changes = {
                  status: update.status,
                  currentAttempt: update.attempt,
                  reopens: update.reopens,
                };
                return update.reopens > job.reopens ? { ...changes, finishedAt: null } : changes;
              },
            }),
          );
        }
        return unknown;
      },

      retain(ids: readonly string[]): () => void {
        const map = store.entityMap();
        for (const id of ids) {
          pins.set(id, (pins.get(id) ?? 0) + 1);
          if (map[id] !== undefined) {
            touch(id);
          }
        }
        let released = false;
        return () => {
          if (released) {
            return;
          }
          released = true;
          for (const id of ids) {
            const count = (pins.get(id) ?? 1) - 1;
            if (count === 0) {
              pins.delete(id);
            } else {
              pins.set(id, count);
            }
          }
          evict();
        };
      },
    };
  }),
);
