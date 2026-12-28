import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withViewTransitions } from '@angular/router';
import { skipSamePageTransitions } from './view-transitions';

@Component({ template: '' })
class Page {}

describe('skipSamePageTransitions', () => {
  let skips: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    skips = vi.fn();
    const done = Promise.resolve();
    Object.defineProperty(document, 'startViewTransition', {
      configurable: true,
      value: (update: () => Promise<void>) => {
        void update();
        return { skipTransition: skips, finished: done, ready: done, updateCallbackDone: done };
      },
    });
    TestBed.configureTestingModule({
      providers: [
        provideRouter(
          [
            { path: 'runs/:id', component: Page },
            { path: 'jobs', component: Page },
          ],
          withViewTransitions({ onViewTransitionCreated: skipSamePageTransitions }),
        ),
      ],
    });
  });

  afterEach(() => {
    Reflect.deleteProperty(document, 'startViewTransition');
  });

  it('skips the transition when only query params change and keeps it for another page', async () => {
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/runs/1');
    skips.mockClear();

    await router.navigateByUrl('/runs/1?task=a');
    expect(skips).toHaveBeenCalledTimes(1);

    await router.navigateByUrl('/runs/2?task=a');
    await router.navigateByUrl('/jobs');
    expect(skips).toHaveBeenCalledTimes(1);
  });
});
