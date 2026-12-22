import { TestBed } from '@angular/core/testing';
import { patchState, signalStore, withMethods } from '@ngrx/signals';
import { setError, setLoaded, setLoading, withRequestStatus } from './with-request-status';

const TestStore = signalStore(
  withRequestStatus(),
  withMethods((store) => ({
    start: () => {
      patchState(store, setLoading());
    },
    succeed: () => {
      patchState(store, setLoaded());
    },
    fail: (error: unknown) => {
      patchState(store, setError(error));
    },
  })),
);

describe('withRequestStatus', () => {
  it('tracks loading, success and failure', () => {
    TestBed.configureTestingModule({ providers: [TestStore] });
    const store = TestBed.inject(TestStore);
    expect(store.requestStatus()).toBe('idle');

    store.start();
    expect(store.isLoading()).toBe(true);

    store.succeed();
    expect(store.isLoaded()).toBe(true);
    expect(store.error()).toBeNull();

    const failure = new Error('offline');
    store.fail(failure);
    expect(store.isLoading()).toBe(false);
    expect(store.error()).toBe(failure);
  });
});
