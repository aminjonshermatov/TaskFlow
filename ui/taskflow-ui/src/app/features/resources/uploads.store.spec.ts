import { TestBed } from '@angular/core/testing';
import { ResourceUploader, type UploadProgress } from '@entities/resource/data/resource-uploader';
import { resource } from '@entities/resource/testing/resource-fixtures';
import { Subject } from 'rxjs';
import { UPLOAD_PROGRESS_INTERVAL_MS, UploadsStore } from './uploads.store';

describe('UploadsStore', () => {
  let progress: Subject<UploadProgress>;
  let store: InstanceType<typeof UploadsStore>;

  beforeEach(() => {
    vi.useFakeTimers();
    progress = new Subject();
    TestBed.configureTestingModule({
      providers: [{ provide: ResourceUploader, useValue: { upload: () => progress } }],
    });
    store = TestBed.inject(UploadsStore);
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  const file = new File(['x'], 'x.bin');

  it('shows throttled progress by phase and drops a finished upload with a notice', () => {
    let uploaded = 0;
    store.uploaded$.subscribe(() => uploaded++);
    store.start({ name: 'x.bin', files: [{ path: 'x.bin', file }] }, 7);

    progress.next({ phase: 'preparing', loaded: 1, total: 4 });
    progress.next({ phase: 'preparing', loaded: 2, total: 4 });
    expect(store.uploads().map(({ phase, percent }) => ({ phase, percent }))).toEqual([
      { phase: 'preparing', percent: 25 },
    ]);
    vi.advanceTimersByTime(UPLOAD_PROGRESS_INTERVAL_MS);
    expect(store.uploads()[0]?.percent).toBe(50);

    progress.next({ phase: 'checking' });
    expect(store.uploads()[0]?.phase).toBe('checking');

    progress.next({ phase: 'done', resource: resource('r') });
    progress.complete();
    vi.advanceTimersByTime(UPLOAD_PROGRESS_INTERVAL_MS);
    expect(store.uploads()).toEqual([]);
    expect(uploaded).toBe(1);
  });

  it('keeps a failed upload with its error until dismissed, and cancel stops a running one', () => {
    store.start({ name: 'x.bin', files: [{ path: 'x.bin', file }] }, 7);
    progress.error(new Error('boom'));
    expect(store.uploads()[0]?.phase).toBe('failed');
    expect(store.uploads()[0]?.error).not.toBeNull();
    store.dismiss(store.uploads()[0]?.id ?? '');
    expect(store.uploads()).toEqual([]);

    const running = new Subject<UploadProgress>();
    progress = running;
    TestBed.inject(ResourceUploader).upload = () => running;
    store.start({ name: 'x.bin', files: [{ path: 'x.bin', file }] }, 7);
    store.cancel(store.uploads()[0]?.id ?? '');
    expect(store.uploads()).toEqual([]);
    expect(running.observed).toBe(false);
  });
});
