import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideApi } from '@core/api/provide-api';
import { APP_CONFIG } from '@core/config/app-config';
import { JobEvents } from '@entities/job/data/job-events';
import { resource } from '@entities/resource/testing/resource-fixtures';
import { NEVER, Subject } from 'rxjs';
import ResourcesPage from './resources-page';
import { ResourcesStore } from './resources.store';
import { type Upload, UploadsStore } from './uploads.store';

describe('ResourcesPage', () => {
  let backend: HttpTestingController;
  let uploads: ReturnType<typeof signal<readonly Upload[]>>;
  let start: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    uploads = signal<readonly Upload[]>([]);
    start = vi.fn();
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
        { provide: JobEvents, useValue: { updates$: NEVER, opened$: NEVER } },
        {
          provide: UploadsStore,
          useValue: {
            uploads,
            uploaded$: new Subject<void>(),
            start,
            cancel: vi.fn(),
            dismiss: vi.fn(),
          },
        },
        ResourcesStore,
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  async function render() {
    const fixture = TestBed.createComponent(ResourcesPage);
    await fixture.whenStable();
    return fixture;
  }

  it('shows status, a download link only for ready resources and links outputs to their job', async () => {
    const fixture = await render();
    backend
      .expectOne((request) => request.url === '/api/resources')
      .flush({
        items: [
          resource('ready'),
          resource('pending', { status: 'pending', size: null }),
          resource('out', {
            kind: 'directory',
            createdBy: { kind: 'job', jobId: 'job-1', attempt: 2, output: 'dist' },
          }),
        ],
        nextAfter: null,
      });
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    const statuses = Array.from(element.querySelectorAll('.tf-resources__status'), (status) =>
      [...status.classList].find((name) => name.startsWith('tf-resources__status--')),
    );
    expect(statuses).toEqual([
      'tf-resources__status--ready',
      'tf-resources__status--pending',
      'tf-resources__status--ready',
    ]);
    expect(
      Array.from(element.querySelectorAll('a.tf-resources__download'), (a) =>
        a.getAttribute('href'),
      ),
    ).toEqual(['/api/resources/ready/content', '/api/resources/out/content']);
    expect(element.querySelector('a.tf-resources__creator--job')?.getAttribute('href')).toBe(
      '/jobs/job-1',
    );
    expect(element.querySelectorAll('.tf-resources__creator--user')).toHaveLength(2);
  });

  it('starts one upload per picked file and one for a picked directory without its root', async () => {
    const fixture = await render();
    backend
      .expectOne((request) => request.url === '/api/resources')
      .flush({ items: [], nextAfter: null });
    const element = fixture.nativeElement as HTMLElement;
    const [filePicker, directoryPicker] = Array.from(
      element.querySelectorAll<HTMLInputElement>('input[type="file"]'),
    );

    const a = new File(['a'], 'a.txt');
    const b = new File(['b'], 'b.txt');
    pick(filePicker, [a, b]);
    const nested = withPath(new File(['n'], 'n.txt'), 'site/assets/n.txt');
    const index = withPath(new File(['i'], 'index.html'), 'site/index.html');
    pick(directoryPicker, [nested, index]);

    expect(start.mock.calls).toEqual([
      [{ kind: 'file', name: 'a.txt', file: a }, 7],
      [{ kind: 'file', name: 'b.txt', file: b }, 7],
      [
        {
          kind: 'directory',
          name: 'site',
          files: [
            { path: 'assets/n.txt', file: nested },
            { path: 'index.html', file: index },
          ],
        },
        7,
      ],
    ]);
  });

  it('shows the phase and progress of running uploads and the error of a failed one', async () => {
    const fixture = await render();
    backend
      .expectOne((request) => request.url === '/api/resources')
      .flush({ items: [], nextAfter: null });
    uploads.set([
      { id: 'u1', name: 'big.bin', kind: 'file', phase: 'uploading', percent: 42, error: null },
      {
        id: 'u2',
        name: 'bad.bin',
        kind: 'file',
        phase: 'failed',
        percent: 0,
        error: { message: 'm', detail: null },
      },
    ]);
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    const rows = Array.from(element.querySelectorAll('.tf-resources__uploading'), (row) =>
      [...row.classList].find((name) => name.startsWith('tf-resources__uploading--')),
    );
    expect(rows).toEqual(['tf-resources__uploading--uploading', 'tf-resources__uploading--failed']);
    expect(element.querySelector('mat-progress-bar')?.getAttribute('aria-valuenow')).toBe('42');
    expect(element.querySelectorAll('.tf-resources__upload-error')).toHaveLength(1);
  });
});

function withPath(file: File, path: string): File {
  Object.defineProperty(file, 'webkitRelativePath', { value: path });
  return file;
}

function pick(input: HTMLInputElement | undefined, files: File[]): void {
  if (input === undefined) {
    throw new Error('No file input');
  }
  Object.defineProperty(input, 'files', { value: files, configurable: true });
  input.dispatchEvent(new Event('change'));
}
