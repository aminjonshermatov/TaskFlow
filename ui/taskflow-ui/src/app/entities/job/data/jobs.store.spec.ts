import { TestBed } from '@angular/core/testing';
import { watchState } from '@ngrx/signals';
import { jobFixture, updateFixture } from '../testing/job-fixtures';
import { JobsStore, MAX_CACHED_JOBS } from './jobs.store';

describe('JobsStore', () => {
  const id = jobFixture().id;
  let store: InstanceType<typeof JobsStore>;

  beforeEach(() => {
    store = TestBed.inject(JobsStore);
  });

  function stateChanges(): () => number {
    let changes = -1;
    TestBed.runInInjectionContext(() => {
      watchState(store, () => changes++);
    });
    return () => changes;
  }

  describe('upsert', () => {
    it('keeps a newer job when an older API response arrives', () => {
      store.upsert([jobFixture({ status: 'running' })]);

      store.upsert([jobFixture({ status: 'queued' })]);

      expect(store.byId(id)?.status).toBe('running');
    });

    it('takes a response of the same progress: it carries the full fields', () => {
      store.upsert([jobFixture({ status: 'succeeded' })]);

      store.upsert([jobFixture({ status: 'succeeded', finishedAt: '2026-12-22T10:01:00Z' })]);

      expect(store.byId(id)?.finishedAt).toBe('2026-12-22T10:01:00Z');
    });

    it('replaces the whole job, so stale fields do not survive', () => {
      store.upsert([jobFixture({ attempts: [] })]);

      store.upsert([jobFixture({ status: 'running' })]);

      expect(store.byId(id)).not.toHaveProperty('attempts');
    });
  });

  describe('applyUpdates', () => {
    it('applies a batch in one state change and skips events that arrived late', () => {
      const other = jobFixture({ id: 'other', status: 'scheduled', currentAttempt: 0 });
      store.upsert([jobFixture(), other]);
      const changes = stateChanges();

      const unknown = store.applyUpdates([
        updateFixture(id, 'succeeded', 1),
        updateFixture(id, 'running', 1),
        updateFixture('other', 'queued', 1),
        updateFixture('other', 'scheduled', 0),
      ]);

      expect(changes()).toBe(1);
      expect(unknown).toEqual([]);
      expect(store.byId(id)?.status).toBe('succeeded');
      expect(store.byId('other')).toMatchObject({ status: 'queued', currentAttempt: 1 });
    });

    it('moves to the next attempt after retrying', () => {
      store.upsert([jobFixture({ status: 'retrying' })]);

      store.applyUpdates([updateFixture(id, 'queued', 2)]);

      expect(store.byId(id)).toMatchObject({ status: 'queued', currentAttempt: 2 });
    });

    it('never leaves a terminal status', () => {
      store.upsert([jobFixture({ status: 'canceled' })]);
      const changes = stateChanges();

      store.applyUpdates([updateFixture(id, 'running', 1), updateFixture(id, 'queued', 2)]);

      expect(changes()).toBe(0);
      expect(store.byId(id)?.status).toBe('canceled');
    });

    it('leaves a terminal status for a manual retry and ignores the closed round', () => {
      store.upsert([jobFixture({ status: 'failed', finishedAt: '2026-12-22T10:01:00Z' })]);

      store.applyUpdates([updateFixture(id, 'retrying', 1, 1)]);
      expect(store.byId(id)?.finishedAt).toBeNull();
      store.applyUpdates([updateFixture(id, 'failed', 1)]);
      store.upsert([jobFixture({ status: 'failed' })]);

      expect(store.byId(id)).toMatchObject({ status: 'retrying', currentAttempt: 1, reopens: 1 });
    });

    it('reports updates for jobs it does not hold', () => {
      const update = updateFixture('missing', 'scheduled', 0);

      expect(store.applyUpdates([update])).toEqual([update]);
      expect(store.byId('missing')).toBeUndefined();
    });
  });

  describe('eviction', () => {
    function fill(count: number, prefix: string): string[] {
      const ids = Array.from({ length: count }, (_, index) => `${prefix}-${String(index)}`);
      store.upsert(ids.map((jobId) => jobFixture({ id: jobId })));
      return ids;
    }

    it('drops the least recently used jobs above the limit', () => {
      const [oldest] = fill(MAX_CACHED_JOBS, 'a');

      fill(1, 'b');

      expect(store.ids()).toHaveLength(MAX_CACHED_JOBS);
      expect(store.byId(oldest ?? '')).toBeUndefined();
      expect(store.byId('b-0')).toBeDefined();
    });

    it('never drops a retained job, and lets it go after release', () => {
      const [oldest] = fill(MAX_CACHED_JOBS, 'a');
      const release = store.retain([oldest ?? '']);

      fill(1, 'b');
      expect(store.byId(oldest ?? '')).toBeDefined();

      release();
      release();
      fill(MAX_CACHED_JOBS, 'c');
      expect(store.byId(oldest ?? '')).toBeUndefined();
    });

    it('stays within the limit when ids that were never cached were retained', () => {
      const releases = Array.from({ length: 10 }, (_, index) =>
        store.retain([`ghost-${String(index)}`]),
      );
      for (const release of releases) {
        release();
      }

      fill(MAX_CACHED_JOBS + 5, 'a');

      expect(store.ids()).toHaveLength(MAX_CACHED_JOBS);
    });

    it('keeps a job retained before it was loaded', () => {
      store.retain(['early']);
      store.upsert([jobFixture({ id: 'early' })]);

      fill(MAX_CACHED_JOBS, 'a');

      expect(store.byId('early')).toBeDefined();
    });
  });
});
