import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DeferBlockBehavior, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { APP_CONFIG } from '@core/config/app-config';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { provideIcons } from '@core/icons/icons';
import { API_ERROR_MESSAGES } from '@core/http/api-error';
import { Notifier } from '@core/notifications/notifier';
import { Subject } from 'rxjs';
import { JobEvents } from '../../data/job-events';
import { JobsStore } from '../../data/jobs.store';
import { jobFixture } from '../../testing/job-fixtures';
import { resource } from '@entities/resource/testing/resource-fixtures';
import { FORMAT_NUMBER } from '@shared/format/number';
import { formatDuration } from '@shared/format/duration';
import { JOB_STATUS_VIEWS } from '../job-status-chip';
import { JobCard } from './job-card';

const ID = '0194f3a2-0000-7000-8000-0000000000c1';

describe('JobCard', () => {
  let backend: HttpTestingController;
  let notifier: { error: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    notifier = { error: vi.fn() };
    TestBed.configureTestingModule({
      deferBlockBehavior: DeferBlockBehavior.Manual,
      providers: [
        provideRouter([]),
        provideTaskFlowHttp(),
        provideHttpClientTesting(),
        provideIcons(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 5_000 },
        },
        { provide: JobEvents, useValue: { updates$: new Subject(), opened$: new Subject() } },
        { provide: Notifier, useValue: notifier },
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
    return { fixture, element };
  }

  it('shows tags as links to the filtered list and keeps the description when the list updates the job', async () => {
    const job = jobFixture({ id: ID, name: 'Nightly', tags: ['backup', 'db'], status: 'running' });
    const { fixture, element } = await render({
      ...job,
      description: 'line 1\nline 2',
      attempts: [],
    });

    const links = [...element.querySelectorAll<HTMLAnchorElement>('.tf-job-card__tag')];
    expect(links.map((link) => link.getAttribute('href'))).toEqual([
      '/jobs?tag=backup',
      '/jobs?tag=db',
    ]);
    const description = (): string | undefined =>
      element.querySelector('.tf-job-card__description')?.textContent ?? undefined;
    expect(description()).toBe('line 1\nline 2');

    TestBed.inject(JobsStore).upsert([{ ...job, status: 'succeeded' }]);
    await fixture.whenStable();

    expect(description()).toBe('line 1\nline 2');
    expect(TestBed.inject(JobsStore).byId(ID)).not.toHaveProperty('description');
  });

  it('links a run task to its run unless the card is already inside that run', async () => {
    const { fixture, element } = await render({
      ...jobFixture({ id: ID, runId: 'run-1', taskKey: 'build' }),
      attempts: [],
    });
    const link = () => element.querySelector('.tf-job-card__run');

    expect(link()?.getAttribute('href')).toBe(`/runs/run-1?task=${ID}`);

    fixture.componentRef.setInput('linkToRun', false);
    await fixture.whenStable();

    expect(link()).toBeNull();
  });

  it('lists the template parameters of a run task', async () => {
    const { element } = await render({
      ...jobFixture({ id: ID, runId: 'run-1', taskKey: 'ship' }),
      attempts: [],
      params: { env: 'prod', branch: 'main' },
    });

    expect(
      [...element.querySelectorAll('.tf-job-card__params-list dt')].map((dt) =>
        dt.textContent.trim(),
      ),
    ).toEqual(['TASKFLOW_PARAM_branch', 'TASKFLOW_PARAM_env']);
  });

  it('links a job created by a schedule to that schedule', async () => {
    const { element } = await render({
      ...jobFixture({ id: ID, triggerId: 'trigger-1' }),
      attempts: [],
    });

    expect(element.querySelector('.tf-job-card__trigger')?.getAttribute('href')).toBe(
      '/schedules/trigger-1',
    );
  });

  it('says a skipped run task had no attempts because it was skipped', async () => {
    const { element } = await render({
      ...jobFixture({ id: ID, runId: 'run-1', taskKey: 'deploy', status: 'upstream_failed' }),
      attempts: [],
    });

    expect(element.querySelector('.tf-job-card__hint--skipped')).not.toBeNull();
    expect(element.querySelector('.tf-job-card__hint--no-attempts')).toBeNull();
  });

  it('lists inputs by source with downloads and outputs by their resource state', async () => {
    const { element } = await render({
      ...jobFixture({
        id: ID,
        runId: 'run-1',
        taskKey: 'report',
        status: 'succeeded',
        currentAttempt: 1,
      }),
      attempts: [],
      inputs: [
        {
          path: 'inputs/build/dist',
          resourceId: 'r-dist',
          parentKey: 'build',
          output: 'dist',
          parentStatus: 'succeeded',
          resource: resource('r-dist', { fileCount: 3 }),
        },
        {
          path: 'inputs/data.csv',
          resourceId: 'r-data',
          parentKey: null,
          output: null,
          parentStatus: null,
          resource: resource('r-data'),
        },
        {
          path: 'inputs/test/report',
          resourceId: null,
          parentKey: 'test',
          output: 'report',
          parentStatus: 'failed',
          resource: null,
        },
      ],
      outputs: [
        { name: 'html', path: 'out/html', resource: resource('r-html') },
        {
          name: 'log',
          path: 'out/log',
          resource: resource('r-log', { status: 'failed', size: null }),
        },
        { name: 'later', path: 'out/later', resource: null },
      ],
    });

    const inputs = Array.from(
      element.querySelectorAll('.tf-job-resources__block:first-of-type .tf-job-resources__item'),
    );
    expect(
      inputs.map((item) => item.classList.contains('tf-job-resources__item--missing')),
    ).toEqual([false, false, true]);
    expect(
      inputs.map((item) => item.querySelector('.tf-job-resources__source--parent') !== null),
    ).toEqual([true, false, true]);
    expect(
      element.querySelectorAll(
        '.tf-job-resources tf-job-status-chip, tf-job-card-resources tf-job-status-chip',
      ),
    ).toHaveLength(2);
    const outputs = Array.from(
      element.querySelectorAll('.tf-job-resources__block:last-of-type .tf-job-resources__item'),
      (item) => [...item.classList].find((name) => name.startsWith('tf-job-resources__item--')),
    );
    expect(outputs).toEqual([
      'tf-job-resources__item--ready',
      'tf-job-resources__item--failed',
      'tf-job-resources__item--none',
    ]);
    expect(
      element.querySelector('.tf-job-resources__item--none .tf-job-resources__note--not-left'),
    ).not.toBeNull();
    expect(
      Array.from(element.querySelectorAll('a.tf-job-resources__download'), (a) =>
        a.getAttribute('href'),
      ),
    ).toEqual([
      '/api/resources/r-dist/content',
      '/api/resources/r-data/content',
      '/api/resources/r-html/content',
    ]);
  });

  it('shows no input or output blocks for a job without resources', async () => {
    const { element } = await render({
      ...jobFixture({ id: ID }),
      attempts: [],
      inputs: [],
      outputs: [],
    });

    expect(element.querySelector('.tf-job-resources__block')).toBeNull();
  });

  it('shows no tags or description block for a job without them', async () => {
    const { element } = await render({ ...jobFixture({ id: ID }), attempts: [] });

    expect(element.querySelector('.tf-job-card__about')).toBeNull();
  });

  it('shows fields, retry policy and one row per attempt', async () => {
    const { element } = await render({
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
          memoryMiB: 512,
          cpuMillis: 1000,
        },
        {
          attempt: 2,
          workerId: 'worker-b',
          result: null,
          exitCode: null,
          error: null,
          startedAt: '2026-12-22T10:00:20Z',
          finishedAt: null,
          memoryMiB: 768,
          cpuMillis: 1500,
        },
      ],
    });

    expect(element.querySelector('pre')?.textContent).toBe('sleep 1 && echo done');
    expect(element.querySelector('.tf-job-retry-policy__retries')?.textContent).toContain(
      'lost, failed',
    );
    expect(element.querySelectorAll('tf-job-attempt-row')).toHaveLength(2);
    expect(element.querySelector('tf-job-attempt-row tf-elapsed')?.textContent.trim()).toBe(
      formatDuration(5_000),
    );
    expect(element.querySelectorAll('.tf-job-attempt-row__none')).toHaveLength(1);
    const applied = Array.from(
      element.querySelectorAll('.tf-job-card-fields__applied'),
      (value) => /[\d.,]+/.exec(value.textContent)?.[0],
    );
    expect(applied).toEqual(['768', TestBed.inject(FORMAT_NUMBER)(1.5)]);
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
    expect(mark?.getAttribute('aria-label')).toContain(JOB_STATUS_VIEWS.canceled.label);
    expect(mark?.getAttribute('aria-label')).toContain(JOB_STATUS_VIEWS.failed.label);
    expect(element.querySelector('.tf-job-card__cancel')).toBeNull();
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
    expect(durations.slice(-2)).toEqual(['—', formatDuration(60_000)]);
    vi.useRealTimers();
  });

  it('explains that a job canceled before start has no attempts', async () => {
    const { element } = await render({
      ...jobFixture({ id: ID, status: 'canceled', currentAttempt: 0 }),
      attempts: [],
    });

    expect(element.querySelector('.tf-job-card__hint--no-attempts')).not.toBeNull();
  });

  it('asks in a dialog and then sends the cancel request', async () => {
    const { fixture, element } = await render({
      ...jobFixture({ id: ID, status: 'running' }),
      attempts: [],
    });

    element.querySelector<HTMLButtonElement>('.tf-job-card__cancel')?.click();
    await fixture.whenStable();
    const confirm = [
      ...document.querySelectorAll<HTMLButtonElement>('mat-dialog-actions button'),
    ].at(-1);
    expect(document.querySelector('tf-confirm-dialog')).not.toBeNull();
    confirm?.click();
    await new Promise((resolve) => setTimeout(resolve, 300));
    await fixture.whenStable();

    backend
      .expectOne({ method: 'POST', url: `/api/jobs/${ID}/cancel` })
      .flush(null, { status: 202, statusText: 'Accepted' });
    await fixture.whenStable();
    expect(element.querySelector('.tf-job-card__note--requested')).not.toBeNull();
  });

  it('retries a run task with its finished tasks below when the box is ticked', async () => {
    const { fixture, element } = await render({
      ...jobFixture({ id: ID, status: 'failed', runId: 'run-1', taskKey: 'test' }),
      attempts: [],
    });
    expect(element.querySelector('.tf-job-card__cancel')).toBeNull();

    element.querySelector<HTMLButtonElement>('.tf-job-card__retry')?.click();
    await fixture.whenStable();
    document.querySelector<HTMLInputElement>('.tf-retry-dialog__all input')?.click();
    await fixture.whenStable();
    document.querySelector<HTMLButtonElement>('.tf-retry-dialog__confirm')?.click();
    await new Promise((resolve) => setTimeout(resolve, 300));
    await fixture.whenStable();

    const request = backend.expectOne({ method: 'POST', url: `/api/jobs/${ID}/retry` });
    expect(request.request.body).toEqual({ attempt: 1, downstream: 'all' });
    request.flush(null, { status: 202, statusText: 'Accepted' });
    await fixture.whenStable();
    expect(element.querySelector('.tf-job-card__note--requested')).not.toBeNull();
    expect(element.querySelector<HTMLButtonElement>('.tf-job-card__retry')?.disabled).toBe(true);
  });

  it('retries a standalone job without the downstream choice', async () => {
    const { fixture, element } = await render({
      ...jobFixture({ id: ID, status: 'lost' }),
      attempts: [],
    });

    element.querySelector<HTMLButtonElement>('.tf-job-card__retry')?.click();
    await fixture.whenStable();
    expect(document.querySelector('.tf-retry-dialog__all')).toBeNull();
    document.querySelector<HTMLButtonElement>('.tf-retry-dialog__confirm')?.click();
    await new Promise((resolve) => setTimeout(resolve, 300));
    await fixture.whenStable();

    backend
      .expectOne({ method: 'POST', url: `/api/jobs/${ID}/retry` })
      .flush(null, { status: 202, statusText: 'Accepted' });
  });

  it('offers no retry for a succeeded job', async () => {
    const { element } = await render({
      ...jobFixture({ id: ID, status: 'succeeded' }),
      attempts: [],
    });

    expect(element.querySelector('.tf-job-card__retry')).toBeNull();
  });

  it('says the job does not exist on 404, without a second message in a snack bar', async () => {
    const { element } = await render(null, 404);

    expect(element.querySelector('.tf-job-card__message')).not.toBeNull();
    expect(notifier.error).not.toHaveBeenCalled();
  });

  it('shows why loading failed in the card itself', async () => {
    const { element } = await render({ title: 'Error', detail: 'Boom.', status: 500 }, 500);

    const problem = element.querySelector('.tf-job-card__problem--load');
    expect(problem?.querySelector('.tf-error-text__message')?.textContent.trim()).toBe(
      API_ERROR_MESSAGES.server,
    );
    expect(problem?.querySelector('.tf-error-text__detail')?.textContent.trim()).toBe('Boom.');
    expect(notifier.error).not.toHaveBeenCalled();
  });

  describe('terminal', () => {
    const button = (element: HTMLElement) =>
      element.querySelector<HTMLButtonElement>('.tf-job-card__terminal');
    const panel = (element: HTMLElement) =>
      element.querySelector('.tf-job-card__terminal-placeholder');

    it.each([
      { status: 'running', terminalEnabled: true, offered: true },
      { status: 'running', terminalEnabled: false, offered: false },
      { status: 'queued', terminalEnabled: true, offered: false },
      { status: 'succeeded', terminalEnabled: true, offered: false },
    ] as const)(
      'is offered: $offered for a $status job with terminalEnabled $terminalEnabled',
      async ({ status, terminalEnabled, offered }) => {
        const { element } = await render({
          ...jobFixture({ id: ID, status }),
          attempts: [],
          terminalEnabled,
        });

        expect(button(element) !== null).toBe(offered);
        expect(TestBed.inject(JobsStore).byId(ID)).not.toHaveProperty('terminalEnabled');
      },
    );

    it('stays on the screen after the job ends and closes when the card shows another job', async () => {
      const job = jobFixture({ id: ID, status: 'running' });
      const { fixture, element } = await render({ ...job, attempts: [], terminalEnabled: true });
      button(element)?.click();
      await fixture.whenStable();
      expect(panel(element)).not.toBeNull();
      expect(button(element)).toBeNull();

      TestBed.inject(JobsStore).upsert([{ ...job, status: 'succeeded' }]);
      await fixture.whenStable();
      expect(panel(element)).not.toBeNull();

      const other = '0194f3a2-0000-7000-8000-0000000000c2';
      fixture.componentRef.setInput('jobId', other);
      await fixture.whenStable();
      backend
        .expectOne(`/api/jobs/${other}`)
        .flush({ ...job, id: other, attempts: [], terminalEnabled: true });
      await fixture.whenStable();

      expect(panel(element)).toBeNull();
      expect(button(element)).not.toBeNull();
    });

    it('marks only the attempt whose terminal was opened', async () => {
      const attempt = {
        workerId: 'worker-a',
        result: null,
        exitCode: null,
        error: null,
        startedAt: '2026-12-22T10:00:00Z',
        finishedAt: null,
        memoryMiB: null,
        cpuMillis: null,
      };
      const { element } = await render({
        ...jobFixture({ id: ID, status: 'running', currentAttempt: 2 }),
        attempts: [
          { ...attempt, attempt: 1, terminalOpenedAt: null },
          { ...attempt, attempt: 2, terminalOpenedAt: '2026-12-22T10:00:05Z' },
        ],
      });

      expect(
        [...element.querySelectorAll('tf-job-attempt-row')].map(
          (row) => row.querySelector('.tf-job-attempt-row__terminal') !== null,
        ),
      ).toEqual([false, true]);
    });
  });
});
