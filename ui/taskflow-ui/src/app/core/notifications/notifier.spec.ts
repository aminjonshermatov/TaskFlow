import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { NOTIFICATION_DURATION_MS, Notifier } from './notifier';

describe('Notifier', () => {
  let openFromComponent: ReturnType<typeof vi.fn>;
  let now: number;

  beforeEach(() => {
    openFromComponent = vi.fn();
    now = 1_000_000;
    vi.spyOn(performance, 'now').mockImplementation(() => now);
    TestBed.configureTestingModule({
      providers: [{ provide: MatSnackBar, useValue: { openFromComponent } }],
    });
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  const offline = { message: 'offline', detail: null };
  const unavailable = { message: 'unavailable', detail: null };

  it('shows a message once per window, but shows a different message right away', async () => {
    const notifier = TestBed.inject(Notifier);

    notifier.error(offline);
    notifier.error(offline);
    notifier.error(unavailable);
    await vi.waitFor(() => {
      expect(openFromComponent).toHaveBeenCalledTimes(2);
    });

    now += NOTIFICATION_DURATION_MS;
    notifier.error(unavailable);
    await vi.waitFor(() => {
      expect(openFromComponent).toHaveBeenCalledTimes(3);
    });
  });

  it('passes the server detail to the snack bar and tells errors apart by it', async () => {
    const notifier = TestBed.inject(Notifier);

    notifier.error({ message: 'failed', detail: 'Job is already finished.' });
    notifier.error({ message: 'failed', detail: 'Job not found.' });

    await vi.waitFor(() => {
      expect(openFromComponent).toHaveBeenCalledTimes(2);
    });
    expect(openFromComponent.mock.calls[0]?.[1]).toMatchObject({
      data: { message: 'failed', detail: 'Job is already finished.' },
    });
  });
});
