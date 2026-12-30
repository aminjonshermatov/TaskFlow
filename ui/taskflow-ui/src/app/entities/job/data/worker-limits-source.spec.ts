import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { APP_CONFIG } from '@core/config/app-config';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { Notifier } from '@core/notifications/notifier';
import { WorkerLimitsSource } from './worker-limits-source';

const WORKER = {
  id: 'w1',
  host: 'w1',
  slots: 4,
  runningJobIds: [],
  limits: {
    defaultMemoryMiB: 1024,
    maxMemoryMiB: 8192,
    defaultCpuMillis: 1000,
    maxCpuMillis: 4000,
  },
  lastSeenAt: '2026-12-22T10:00:00Z',
};

describe('WorkerLimitsSource', () => {
  let backend: HttpTestingController;
  let source: WorkerLimitsSource;
  let notifier: { error: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    notifier = { error: vi.fn() };
    TestBed.configureTestingModule({
      providers: [
        provideTaskFlowHttp(),
        provideHttpClientTesting(),
        { provide: APP_CONFIG, useValue: { apiBaseUrl: '', httpRetryDelaysMs: [] } },
        { provide: Notifier, useValue: notifier },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    source = TestBed.inject(WorkerLimitsSource);
  });

  afterEach(() => {
    backend.verify();
  });

  it('keeps the same value when a refresh brings the same limits', () => {
    source.refresh();
    backend.expectOne('/api/workers').flush([WORKER]);
    const first = source.limits();
    expect(first?.memoryMiB.byDefault).toEqual({ min: 1024, max: 1024 });

    source.refresh();
    backend.expectOne('/api/workers').flush([WORKER, { ...WORKER, id: 'w2' }]);
    expect(source.limits()).toBe(first);
  });

  it('keeps the last limits after a failure, stays silent and can be refreshed again', () => {
    source.refresh();
    backend.expectOne('/api/workers').flush([WORKER]);

    source.refresh();
    backend.expectOne('/api/workers').error(new ProgressEvent('error'));
    expect(source.limits()).not.toBeNull();
    expect(notifier.error).not.toHaveBeenCalled();

    source.refresh();
    backend.expectOne('/api/workers').flush([]);
    expect(source.limits()).toBeNull();
  });
});
