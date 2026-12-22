import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { IntentPreloading } from './intent-preloading';

describe('IntentPreloading', () => {
  let idleCallbacks: IdleRequestCallback[];

  beforeEach(() => {
    idleCallbacks = [];
    vi.stubGlobal('requestIdleCallback', (callback: IdleRequestCallback) => {
      idleCallbacks.push(callback);
      return idleCallbacks.length;
    });
    vi.stubGlobal('cancelIdleCallback', vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    Reflect.deleteProperty(navigator, 'connection');
  });

  function runIdleCallbacks(): void {
    for (const callback of idleCallbacks.splice(0)) {
      callback({ didTimeout: false, timeRemaining: () => 50 });
    }
  }

  it('loads a route as soon as a link to it shows intent', () => {
    const strategy = TestBed.inject(IntentPreloading);
    const load = vi.fn(() => of('loaded'));
    strategy.preload({ path: 'workers' }, load).subscribe();

    strategy.request('jobs');
    expect(load).not.toHaveBeenCalled();

    strategy.request('workers');
    strategy.request('workers');
    expect(load).toHaveBeenCalledOnce();
  });

  it('loads the remaining routes when the browser is idle', () => {
    const strategy = TestBed.inject(IntentPreloading);
    const load = vi.fn(() => of('loaded'));
    strategy.preload({ path: 'jobs/new' }, load).subscribe();
    expect(load).not.toHaveBeenCalled();

    runIdleCallbacks();

    expect(load).toHaveBeenCalledOnce();
  });

  it('skips idle preloading when the user asked to save data', () => {
    Object.defineProperty(navigator, 'connection', {
      value: { saveData: true },
      configurable: true,
    });
    const strategy = TestBed.inject(IntentPreloading);
    const load = vi.fn(() => of('loaded'));
    strategy.preload({ path: 'workers' }, load).subscribe();

    runIdleCallbacks();
    expect(load).not.toHaveBeenCalled();

    strategy.request('workers');
    expect(load).toHaveBeenCalledOnce();
  });
});
