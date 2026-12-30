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

  it('lists workers, links every running job and hides the host column in compose', async () => {
    const fixture = await render();

    backend.expectOne('/api/workers').flush([
      {
        id: 'w1',
        host: 'w1',
        slots: 4,
        runningJobIds: ['job-1', 'job-2'],
        limits: {
          defaultMemoryMiB: 512,
          maxMemoryMiB: 800,
          defaultCpuMillis: 1000,
          maxCpuMillis: 4000,
        },
        lastSeenAt: new Date().toISOString(),
      },
      {
        id: 'w2',
        host: 'w2',
        slots: 4,
        runningJobIds: [],
        limits: null,
        lastSeenAt: new Date().toISOString(),
      },
    ]);
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    const headers = Array.from(element.querySelectorAll('th'), (th) =>
      [...th.classList].find((name) => name.startsWith('mat-column-')),
    );
    expect(headers).toEqual([
      'mat-column-id',
      'mat-column-job',
      'mat-column-limits',
      'mat-column-lastSeenAt',
    ]);
    expect(element.querySelectorAll('tr[mat-row]')).toHaveLength(2);
    expect(element.querySelector('a[href="/jobs/job-1"]')).not.toBeNull();
    expect(element.querySelector('a[href="/jobs/job-2"]')).not.toBeNull();
    expect(element.querySelectorAll('.tf-workers__idle')).toHaveLength(1);
    expect(element.querySelectorAll('.tf-workers__limits')).toHaveLength(1);
  });

  it('says there are no workers, and shows a retry when the coordinator is unreachable', async () => {
    const fixture = await render();

    backend.expectOne('/api/workers').flush([]);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('.tf-workers__hint--empty')).not.toBeNull();

    TestBed.inject(WorkersStore).refresh();
    backend.expectOne('/api/workers').error(new ProgressEvent('error'));
    await fixture.whenStable();
    expect(element.querySelector('[role="status"] button')).not.toBeNull();
  });
});
