import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideApi } from '@core/api/provide-api';
import { PageVisibility } from '@core/browser/page-visibility';
import { APP_CONFIG } from '@core/config/app-config';
import { of } from 'rxjs';
import WorkersPage from './workers-page';
import { WorkersStore } from './workers.store';

describe('WorkersPage', () => {
  let backend: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        provideApi(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 60_000 },
        },
        { provide: PageVisibility, useValue: { visible$: of(true) } },
        WorkersStore,
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  async function render() {
    const fixture = TestBed.createComponent(WorkersPage);
    await fixture.whenStable();
    return fixture;
  }

  it('lists workers, links the running job and hides the host column in compose', async () => {
    const fixture = await render();

    backend.expectOne('/api/workers').flush([
      { id: 'w1', host: 'w1', runningJobId: 'job-1', lastSeenAt: new Date().toISOString() },
      { id: 'w2', host: 'w2', runningJobId: null, lastSeenAt: new Date().toISOString() },
    ]);
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    const headers = Array.from(element.querySelectorAll('th'), (th) => th.textContent.trim());
    expect(headers).toEqual(['Воркер', 'Выполняет', 'На связи']);
    expect(element.querySelectorAll('tr[mat-row]')).toHaveLength(2);
    expect(element.querySelector('a[href="/jobs/job-1"]')).not.toBeNull();
    expect(element.textContent).toContain('свободен');
  });

  it('says there are no workers, and shows a retry when the coordinator is unreachable', async () => {
    const fixture = await render();

    backend.expectOne('/api/workers').flush([]);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('Нет живых воркеров');

    TestBed.inject(WorkersStore).refresh();
    backend.expectOne('/api/workers').error(new ProgressEvent('error'));
    await fixture.whenStable();
    expect(element.querySelector('[role="status"] button')?.textContent.trim()).toBe('Повторить');
  });
});
