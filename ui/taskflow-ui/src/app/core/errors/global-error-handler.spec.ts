import { TestBed } from '@angular/core/testing';
import { Notifier } from '@core/notifications/notifier';
import { GlobalErrorHandler } from './global-error-handler';

describe('GlobalErrorHandler', () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('logs the error and tells the user', () => {
    const notifier = { error: vi.fn() };
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    TestBed.configureTestingModule({
      providers: [GlobalErrorHandler, { provide: Notifier, useValue: notifier }],
    });
    const error = new Error('boom');

    TestBed.inject(GlobalErrorHandler).handleError(error);

    expect(console.error).toHaveBeenCalledWith(error);
    expect(notifier.error).toHaveBeenCalledOnce();
  });
});
