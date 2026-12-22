import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ERROR_SNACKBAR_THROTTLE_MS, GlobalErrorHandler } from './global-error-handler';

describe('GlobalErrorHandler', () => {
  let open: ReturnType<typeof vi.fn>;
  let now: number;

  beforeEach(() => {
    open = vi.fn();
    now = 1_000_000;
    vi.spyOn(performance, 'now').mockImplementation(() => now);
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    TestBed.configureTestingModule({
      providers: [GlobalErrorHandler, { provide: MatSnackBar, useValue: { open } }],
    });
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('logs every error but shows one snackbar per throttle window', async () => {
    const handler = TestBed.inject(GlobalErrorHandler);

    handler.handleError(new Error('first'));
    handler.handleError(new Error('second'));
    await vi.waitFor(() => {
      expect(open).toHaveBeenCalledOnce();
    });
    expect(console.error).toHaveBeenCalledTimes(2);

    now += ERROR_SNACKBAR_THROTTLE_MS;
    handler.handleError(new Error('third'));
    await vi.waitFor(() => {
      expect(open).toHaveBeenCalledTimes(2);
    });
  });
});
