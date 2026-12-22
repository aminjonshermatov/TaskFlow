import { computed } from '@angular/core';
import { signalStoreFeature, withComputed, withState } from '@ngrx/signals';

export type RequestStatus = 'idle' | 'loading' | 'loaded' | { readonly error: unknown };

export interface RequestStatusState {
  readonly requestStatus: RequestStatus;
}

export function withRequestStatus() {
  return signalStoreFeature(
    withState<RequestStatusState>({ requestStatus: 'idle' }),
    withComputed(({ requestStatus }) => ({
      isLoading: computed(() => requestStatus() === 'loading'),
      isLoaded: computed(() => requestStatus() === 'loaded'),
      error: computed(() => {
        const status = requestStatus();
        return typeof status === 'object' ? status.error : null;
      }),
    })),
  );
}

export function setLoading(): RequestStatusState {
  return { requestStatus: 'loading' };
}

export function setLoaded(): RequestStatusState {
  return { requestStatus: 'loaded' };
}

export function setError(error: unknown): RequestStatusState {
  return { requestStatus: { error } };
}
