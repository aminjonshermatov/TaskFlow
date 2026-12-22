import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { NOTIFICATION_DURATION_MS, Notifier } from './notifier';

describe('Notifier', () => {
  let open: ReturnType<typeof vi.fn>;
  let now: number;

  beforeEach(() => {
    open = vi.fn();
    now = 1_000_000;
    vi.spyOn(performance, 'now').mockImplementation(() => now);
    TestBed.configureTestingModule({ providers: [{ provide: MatSnackBar, useValue: { open } }] });
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('shows a message once per window, but shows a different message right away', async () => {
    const notifier = TestBed.inject(Notifier);

    notifier.error('Нет связи');
    notifier.error('Нет связи');
    notifier.error('Сервис недоступен');
    await vi.waitFor(() => {
      expect(open).toHaveBeenCalledTimes(2);
    });

    now += NOTIFICATION_DURATION_MS;
    notifier.error('Сервис недоступен');
    await vi.waitFor(() => {
      expect(open).toHaveBeenCalledTimes(3);
    });
  });
});
