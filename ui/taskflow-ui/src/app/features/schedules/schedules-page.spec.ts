import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideApi } from '@core/api/provide-api';
import { APP_CONFIG } from '@core/config/app-config';
import { provideIcons } from '@core/icons/icons';
import { Notifier } from '@core/notifications/notifier';
import { triggerFixture } from '@entities/trigger/testing/trigger-fixtures';
import SchedulesPage from './schedules-page';
import { SchedulesStore } from './schedules.store';

describe('SchedulesPage', () => {
  let backend: HttpTestingController;
  const notify = vi.fn();

  beforeEach(() => {
    notify.mockReset();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        provideApi(),
        provideIcons(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 60_000 },
        },
        { provide: Notifier, useValue: { error: notify, info: notify } },
        SchedulesStore,
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  async function render() {
    const fixture = TestBed.createComponent(SchedulesPage);
    await fixture.whenStable();
    return fixture;
  }

  it('marks paused schedules and links each row to its page', async () => {
    const fixture = await render();
    backend
      .expectOne('/api/triggers')
      .flush([
        triggerFixture(),
        triggerFixture({ id: 't-2', paused: true, nextFireAt: null, kind: 'run' }),
      ]);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    const rows = [...element.querySelectorAll('.tf-schedules__row:not(.tf-schedules__row--head)')];
    expect(rows.map((row) => row.classList.contains('tf-schedules__row--paused'))).toEqual([
      false,
      true,
    ]);
    expect(rows.map((row) => row.querySelector('a')?.getAttribute('href'))).toEqual([
      `/schedules/${triggerFixture().id}`,
      '/schedules/t-2',
    ]);
    expect(rows[1]?.querySelector('.tf-schedules__kind--run')).not.toBeNull();
  });

  it('pauses a schedule and shows the trigger the server returned', async () => {
    const fixture = await render();
    backend.expectOne('/api/triggers').flush([triggerFixture()]);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    const toggle = element.querySelector<HTMLButtonElement>('.tf-schedules__toggle');

    toggle?.click();
    await fixture.whenStable();
    expect(toggle?.disabled).toBe(true);
    const request = backend.expectOne(`/api/triggers/${triggerFixture().id}/pause`);
    expect(request.request.method).toBe('POST');
    request.flush(triggerFixture({ paused: true, nextFireAt: null }));
    await fixture.whenStable();

    expect(element.querySelector('.tf-schedules__row--paused')).not.toBeNull();
    expect(toggle?.disabled).toBe(false);
  });

  it('shows a failed pause on the page and keeps the snack bar silent', async () => {
    const fixture = await render();
    backend.expectOne('/api/triggers').flush([triggerFixture()]);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    element.querySelector<HTMLButtonElement>('.tf-schedules__toggle')?.click();
    backend
      .expectOne(`/api/triggers/${triggerFixture().id}/pause`)
      .flush({ title: 'Boom' }, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(element.querySelector('.tf-schedules__action-error')).not.toBeNull();
    expect(notify).not.toHaveBeenCalled();
  });

  it('ignores a poll that started before a pause finished', async () => {
    const fixture = await render();
    backend.expectOne('/api/triggers').flush([triggerFixture()]);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    TestBed.inject(SchedulesStore).refresh();
    const stale = backend.expectOne('/api/triggers');
    element.querySelector<HTMLButtonElement>('.tf-schedules__toggle')?.click();
    backend
      .expectOne(`/api/triggers/${triggerFixture().id}/pause`)
      .flush(triggerFixture({ paused: true, nextFireAt: null, updatedAt: '2026-12-29T11:00:00Z' }));
    stale.flush([triggerFixture()]);
    await fixture.whenStable();

    expect(element.querySelector('.tf-schedules__row--paused')).not.toBeNull();
  });

  it('keeps unchanged triggers between polls', async () => {
    const fixture = await render();
    const store = TestBed.inject(SchedulesStore);
    backend.expectOne('/api/triggers').flush([triggerFixture(), triggerFixture({ id: 't-2' })]);
    await fixture.whenStable();
    const before = store.items();

    store.refresh();
    backend.expectOne('/api/triggers').flush([triggerFixture(), triggerFixture({ id: 't-2' })]);
    expect(store.items()).toBe(before);

    store.refresh();
    backend
      .expectOne('/api/triggers')
      .flush([triggerFixture(), triggerFixture({ id: 't-2', paused: true })]);
    expect(store.items()[0]).toBe(before[0]);
    expect(store.items()[1]).not.toBe(before[1]);
  });

  it('shows the empty state', async () => {
    const fixture = await render();
    backend.expectOne('/api/triggers').flush([]);
    await fixture.whenStable();

    expect(
      (fixture.nativeElement as HTMLElement).querySelector('.tf-schedules__empty'),
    ).not.toBeNull();
  });
});
