import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideApi } from '@core/api/provide-api';
import { APP_CONFIG } from '@core/config/app-config';
import { provideIcons } from '@core/icons/icons';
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
        provideIcons(),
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

  afterEach(() => {
    document.querySelectorAll('.cdk-overlay-container').forEach((overlay) => {
      overlay.remove();
    });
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
            fileCount: 12,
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

  it('adds files and a folder in the dialog and uploads them as one resource under the typed name', async () => {
    const fixture = await render();
    backend
      .expectOne((request) => request.url === '/api/resources')
      .flush({ items: [], nextAfter: null });
    const element = fixture.nativeElement as HTMLElement;

    element.querySelector<HTMLButtonElement>('.tf-resources__add')?.click();
    await fixture.whenStable();
    const dialog = (): HTMLElement => {
      const found = document.querySelector<HTMLElement>('tf-add-resource-dialog');
      if (found === null) {
        throw new Error('dialog not open');
      }
      return found;
    };
    const [filePicker, folderPicker] = Array.from(
      dialog().querySelectorAll<HTMLInputElement>('input[type="file"]'),
    );
    const a = new File(['a'], 'a.txt');
    const b = new File(['b'], 'b.txt');
    pick(filePicker, [a, b]);
    const nested = withPath(new File(['n'], 'n.txt'), 'site/assets/n.txt');
    const index = withPath(new File(['i'], 'index.html'), 'site/index.html');
    pick(folderPicker, [nested, index]);
    await fixture.whenStable();
    expect(dialog().querySelectorAll('.tf-add-resource__item')).toHaveLength(3);
    expect(dialog().querySelectorAll('.tf-add-resource__item--folder')).toHaveLength(1);

    const name = dialog().querySelector<HTMLInputElement>(
      '.tf-add-resource__field input[type="text"]',
    );
    expect(name?.value).toBe('a.txt');
    if (name !== null) {
      name.value = 'bundle';
      name.dispatchEvent(new Event('input'));
    }
    await fixture.whenStable();
    dialog().querySelector<HTMLButtonElement>('.tf-add-resource__submit')?.click();
    await new Promise((resolve) => setTimeout(resolve, 300));
    await fixture.whenStable();

    expect(start.mock.calls).toEqual([
      [
        {
          name: 'bundle',
          files: [
            { path: 'a.txt', file: a },
            { path: 'b.txt', file: b },
            { path: 'site/assets/n.txt', file: nested },
            { path: 'site/index.html', file: index },
          ],
        },
        7,
      ],
    ]);
  });

  it('takes files and several folders dropped at once and highlights the zone while dragging', async () => {
    const fixture = await render();
    backend
      .expectOne((request) => request.url === '/api/resources')
      .flush({ items: [], nextAfter: null });
    (fixture.nativeElement as HTMLElement)
      .querySelector<HTMLButtonElement>('.tf-resources__add')
      ?.click();
    await fixture.whenStable();
    const zone = document.querySelector<HTMLElement>('.tf-add-resource__drop');
    if (zone === null) {
      throw new Error('no drop zone');
    }
    const fileEntry = (fullPath: string) => {
      const name = fullPath.slice(fullPath.lastIndexOf('/') + 1);
      const file = new File(['x'], name);
      return {
        name,
        fullPath,
        isFile: true,
        isDirectory: false,
        file: (ok: (f: File) => void) => {
          ok(file);
        },
      };
    };
    const folder = (name: string, files: string[]) => {
      let read = false;
      return {
        name,
        fullPath: `/${name}`,
        isFile: false,
        isDirectory: true,
        createReader: () => ({
          readEntries: (ok: (entries: unknown[]) => void) => {
            ok(read ? [] : files.map((file) => fileEntry(`/${name}/${file}`)));
            read = true;
          },
        }),
      };
    };
    const dragEvent = (type: string, entries: unknown[] = []) => {
      const event = new Event(type, { bubbles: true, cancelable: true });
      Object.defineProperty(event, 'dataTransfer', {
        value: {
          dropEffect: 'none',
          items: entries.map((entry) => ({ kind: 'file', webkitGetAsEntry: () => entry })),
        },
      });
      return event;
    };

    zone.dispatchEvent(dragEvent('dragover'));
    await fixture.whenStable();
    expect(zone.classList.contains('tf-add-resource__drop--over')).toBe(true);

    zone.dispatchEvent(
      dragEvent('drop', [fileEntry('/a.txt'), folder('xxx', ['a.txt']), folder('bbb', ['a.txt'])]),
    );
    await new Promise((resolve) => setTimeout(resolve, 0));
    await fixture.whenStable();

    expect(zone.classList.contains('tf-add-resource__drop--over')).toBe(false);
    expect(document.querySelectorAll('.tf-add-resource__item')).toHaveLength(3);
    expect(document.querySelectorAll('.tf-add-resource__item--folder')).toHaveLength(2);
    expect(document.querySelector<HTMLButtonElement>('.tf-add-resource__submit')?.disabled).toBe(
      false,
    );
  });

  it('asks whether to pick files or a folder when the zone is clicked', async () => {
    const fixture = await render();
    backend
      .expectOne((request) => request.url === '/api/resources')
      .flush({ items: [], nextAfter: null });
    (fixture.nativeElement as HTMLElement)
      .querySelector<HTMLButtonElement>('.tf-resources__add')
      ?.click();
    await fixture.whenStable();
    const zone = document.querySelector<HTMLElement>('.tf-add-resource__drop');
    const [, folderPicker] = Array.from(
      document.querySelectorAll<HTMLInputElement>('tf-add-resource-dialog input[type="file"]'),
    );
    const opened = vi.fn();
    folderPicker?.addEventListener('click', (event) => {
      event.preventDefault();
      opened();
    });

    expect(document.querySelector('.tf-add-resource__choose-folder')).toBeNull();
    zone?.click();
    await fixture.whenStable();
    document.querySelector<HTMLButtonElement>('.tf-add-resource__choose-folder')?.click();
    await fixture.whenStable();

    expect(opened).toHaveBeenCalledTimes(1);
    expect(zone?.classList.contains('tf-add-resource__drop--choosing')).toBe(false);
  });

  it('does not let the same file be added twice', async () => {
    const fixture = await render();
    backend
      .expectOne((request) => request.url === '/api/resources')
      .flush({ items: [], nextAfter: null });
    (fixture.nativeElement as HTMLElement)
      .querySelector<HTMLButtonElement>('.tf-resources__add')
      ?.click();
    await fixture.whenStable();
    const dialog = document.querySelector<HTMLElement>('tf-add-resource-dialog');
    const filePicker = dialog?.querySelector<HTMLInputElement>('input[type="file"]') ?? undefined;
    pick(filePicker, [new File(['a'], 'a.txt')]);
    pick(filePicker, [new File(['b'], 'a.txt')]);
    await fixture.whenStable();

    expect(dialog?.querySelector<HTMLButtonElement>('.tf-add-resource__submit')?.disabled).toBe(
      true,
    );
    expect(dialog?.querySelector('.tf-add-resource__problem')).not.toBeNull();
    dialog?.querySelector<HTMLButtonElement>('button[mat-dialog-close]')?.click();
    await new Promise((resolve) => setTimeout(resolve, 300));
    await fixture.whenStable();
    expect(start).not.toHaveBeenCalled();
  });

  it('shows the phase and progress of running uploads and the error of a failed one', async () => {
    const fixture = await render();
    backend
      .expectOne((request) => request.url === '/api/resources')
      .flush({ items: [], nextAfter: null });
    uploads.set([
      { id: 'u1', name: 'big.bin', fileCount: 1, phase: 'uploading', percent: 42, error: null },
      {
        id: 'u2',
        name: 'bad.bin',
        fileCount: 1,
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
