import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DeferBlockBehavior, TestBed } from '@angular/core/testing';
import { APP_CONFIG } from '@core/config/app-config';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { provideIcons } from '@core/icons/icons';
import { Notifier } from '@core/notifications/notifier';
import { Subject } from 'rxjs';
import { JobEvents } from '../../data/job-events';
import { jobFixture } from '../../testing/job-fixtures';
import { JobCard } from './job-card';

const ID = '0194f3a2-0000-7000-8000-0000000000c1';

describe('JobCard', () => {
  let backend: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      deferBlockBehavior: DeferBlockBehavior.Manual,
      providers: [
        provideTaskFlowHttp(),
        provideHttpClientTesting(),
        provideIcons(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 5_000 },
        },
        { provide: JobEvents, useValue: { updates$: new Subject(), opened$: new Subject() } },
        { provide: Notifier, useValue: { error: vi.fn() } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    backend.verify();
    document.querySelectorAll('.cdk-overlay-container').forEach((overlay) => {
      overlay.remove();
    });
  });

  async function render(response: object | null, status = 200) {
    const fixture = TestBed.createComponent(JobCard);
    fixture.componentRef.setInput('jobId', ID);
    fixture.detectChanges();
    backend
      .expectOne(`/api/jobs/${ID}`)
      .flush(response, { status, statusText: status === 200 ? 'OK' : 'Error' });
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    const text = (): string => element.textContent.replace(/\s+/g, ' ');
    return { fixture, element, text };
  }

  it('shows fields, retry policy and one row per attempt', async () => {
    const { element, text } = await render({
      ...jobFixture({
        id: ID,
        command: 'sleep 1 && echo done',
        status: 'running',
        currentAttempt: 2,
        retry: { maxAttempts: 3, retryOn: ['lost', 'failed'], backoffSeconds: 10 },
      }),
      attempts: [
        {
          attempt: 1,
          workerId: 'worker-a',
          result: 'failed',
          exitCode: 2,
          error: null,
          startedAt: '2026-12-22T10:00:00Z',
          finishedAt: '2026-12-22T10:00:05Z',
        },
        {
          attempt: 2,
          workerId: 'worker-b',
          result: null,
          exitCode: null,
          error: null,
          startedAt: '2026-12-22T10:00:20Z',
          finishedAt: null,
        },
      ],
    });

    expect(element.querySelector('pre')?.textContent).toBe('sleep 1 && echo done');
    expect(text()).toContain('до 3 попыток при lost, failed, пауза 10 с');
    expect(element.querySelectorAll('tf-job-attempt-row')).toHaveLength(2);
    expect(text()).toContain('5 с');
    expect(text()).toContain('идёт');
  });

  it('marks the last attempt when its result differs from the job status', async () => {
    const { element } = await render({
      ...jobFixture({ id: ID, status: 'canceled', currentAttempt: 1 }),
      attempts: [
        {
          attempt: 1,
          workerId: 'w',
          result: 'failed',
          exitCode: 143,
          error: null,
          startedAt: '2026-12-22T10:00:00Z',
          finishedAt: '2026-12-22T10:00:01Z',
        },
      ],
    });

    const mark = element.querySelector('.tf-job-attempt-row__mismatch');
    expect(mark?.getAttribute('aria-label')).toContain('Статус job-а — «Отменён»');
    expect(element.textContent).not.toContain('Отменить');
  });

  it('does not tick the duration of a lost attempt that has no end', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-22T10:05:00Z'));
    const { element } = await render({
      ...jobFixture({ id: ID, status: 'running', currentAttempt: 2 }),
      attempts: [
        {
          attempt: 1,
          workerId: 'w',
          result: 'lost',
          exitCode: null,
          error: 'attempt lost',
          startedAt: '2026-12-22T10:00:00Z',
          finishedAt: null,
        },
        {
          attempt: 2,
          workerId: 'w2',
          result: null,
          exitCode: null,
          error: null,
          startedAt: '2026-12-22T10:04:00Z',
          finishedAt: null,
        },
      ],
    });

    const durations = [...element.querySelectorAll('tf-elapsed')].map((cell) =>
      cell.textContent.trim(),
    );
    expect(durations.slice(-2)).toEqual(['—', '1 мин 0 с']);
    vi.useRealTimers();
  });

  it('explains that a job canceled before start has no attempts', async () => {
    const { text } = await render({
      ...jobFixture({ id: ID, status: 'canceled', currentAttempt: 0 }),
      attempts: [],
    });

    expect(text()).toContain('Попыток не было');
  });

  it('asks in a dialog and then sends the cancel request', async () => {
    const { fixture, element, text } = await render({
      ...jobFixture({ id: ID, status: 'running' }),
      attempts: [],
    });

    const cancel = [...element.querySelectorAll('button')].find((button) =>
      button.textContent.includes('Отменить'),
    );
    cancel?.click();
    await fixture.whenStable();
    const confirm = [
      ...document.querySelectorAll<HTMLButtonElement>('mat-dialog-actions button'),
    ].at(-1);
    expect(confirm?.textContent).toContain('Отменить job');
    confirm?.click();
    await new Promise((resolve) => setTimeout(resolve, 300));
    await fixture.whenStable();

    backend
      .expectOne({ method: 'POST', url: `/api/jobs/${ID}/cancel` })
      .flush(null, { status: 202, statusText: 'Accepted' });
    await fixture.whenStable();
    expect(text()).toContain('Отмена запрошена');
  });

  it('says the job does not exist on 404', async () => {
    const { text } = await render(null, 404);

    expect(text()).toContain('Job не найден.');
  });
});
