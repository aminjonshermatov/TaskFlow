import { HttpEventType, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideApi } from '@core/api/provide-api';
import { APP_CONFIG } from '@core/config/app-config';
import { TASKFLOW_INTERCEPTORS } from '@core/http/interceptors';
import { Notifier } from '@core/notifications/notifier';
import { Subject } from 'rxjs';
import { RESOURCE_MAX_SIZE_BYTES } from '../model/resource';
import { resource } from '../testing/resource-fixtures';
import type { PrepareSource } from './prepare-protocol';
import { type PrepareEvent, ResourcePreparer } from './resource-preparer';
import {
  UPLOAD_MESSAGES,
  ResourceUploader,
  type UploadProgress,
  fileConflictMessage,
  uploadUserError,
} from './resource-uploader';

describe('ResourceUploader', () => {
  let backend: HttpTestingController;
  let prepared: Subject<PrepareEvent>;
  let prepare: ReturnType<typeof vi.fn>;
  let uploader: ResourceUploader;

  const file = new File(['hello'], 'data.csv');
  const source: PrepareSource = { name: 'data.csv', files: [{ path: 'data.csv', file }] };

  beforeEach(() => {
    prepared = new Subject();
    prepare = vi.fn(() => prepared);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([...TASKFLOW_INTERCEPTORS])),
        provideHttpClientTesting(),
        provideApi(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 5_000 },
        },
        { provide: ResourcePreparer, useValue: { prepare } },
        { provide: Notifier, useValue: { error: vi.fn() } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    uploader = TestBed.inject(ResourceUploader);
  });

  afterEach(() => {
    backend.verify();
  });

  const created = {
    resource: resource('r1', { status: 'pending', size: null, sha256: null }),
    upload: {
      url: 'http://localhost/taskflow/r1?X-Amz-Signature=s',
      method: 'PUT',
      headers: { 'x-amz-checksum-sha256': 'LCa0a2j/xo/5m0U8HTBBNBNCLXBkg7+g+YpeiGJm564=' },
      expiresAt: '2026-12-29T11:00:00Z',
    },
  };

  it('hashes, creates, puts with the signed checksum header, completes and reports each phase', () => {
    const seen: UploadProgress[] = [];
    let finished = false;
    uploader
      .upload(source, 3)
      .subscribe({ next: (p) => seen.push(p), complete: () => (finished = true) });

    prepared.next({ type: 'progress', hashed: 0, total: 5 });
    prepared.next({ type: 'done', blob: file, sha256: 'ab'.repeat(32) });
    prepared.complete();

    const create = backend.expectOne({ method: 'POST', url: '/api/resources' });
    expect(create.request.body).toEqual({
      name: 'data.csv',
      files: ['data.csv'],
      size: 5,
      sha256: 'ab'.repeat(32),
      ttlDays: 3,
    });
    create.flush(created);

    const put = backend.expectOne({ method: 'PUT', url: created.upload.url });
    expect(put.request.headers.get('x-amz-checksum-sha256')).toBe(
      created.upload.headers['x-amz-checksum-sha256'],
    );
    expect(put.request.body).toBe(file);
    put.event({ type: HttpEventType.UploadProgress, loaded: 3, total: 5 });
    put.flush(null);

    backend.expectOne({ method: 'POST', url: '/api/resources/r1/complete' }).flush(resource('r1'));

    expect(seen.map((p) => p.phase)).toEqual(['preparing', 'uploading', 'checking', 'done']);
    expect(seen[1]).toEqual({ phase: 'uploading', loaded: 3, total: 5 });
    expect(finished).toBe(true);
  });

  it('deletes the pending resource when the upload is cancelled', () => {
    const subscription = uploader.upload(source, 7).subscribe();
    prepared.next({ type: 'done', blob: file, sha256: 'ab'.repeat(32) });
    backend.expectOne({ method: 'POST', url: '/api/resources' }).flush(created);
    backend.expectOne({ method: 'PUT', url: created.upload.url });

    subscription.unsubscribe();

    backend
      .expectOne({ method: 'DELETE', url: '/api/resources/r1' })
      .flush(null, { status: 204, statusText: 'No Content' });
  });

  it('reports a storage refusal with its own message and removes the pending resource', () => {
    let error: unknown;
    uploader.upload(source, 7).subscribe({ error: (e: unknown) => (error = e) });
    prepared.next({ type: 'done', blob: file, sha256: 'ab'.repeat(32) });
    backend.expectOne({ method: 'POST', url: '/api/resources' }).flush(created);

    backend
      .expectOne({ method: 'PUT', url: created.upload.url })
      .flush('<Error>BadDigest</Error>', {
        status: 400,
        statusText: 'Bad Request',
      });

    expect(uploadUserError(error).message).toBe(UPLOAD_MESSAGES.storageRejected);
    backend
      .expectOne({ method: 'DELETE', url: '/api/resources/r1' })
      .flush(null, { status: 204, statusText: 'No Content' });
  });

  it('refuses too large or badly named sources before hashing', () => {
    const errors: unknown[] = [];
    const big = {
      ...source,
      files: [{ path: 'big', file: { size: RESOURCE_MAX_SIZE_BYTES + 1 } as File }],
    };
    uploader.upload(big, 7).subscribe({ error: (e: unknown) => errors.push(e) });
    uploader
      .upload({ ...source, name: 'x'.repeat(101) }, 7)
      .subscribe({ error: (e: unknown) => errors.push(e) });
    uploader
      .upload({ name: 'empty', files: [] }, 7)
      .subscribe({ error: (e: unknown) => errors.push(e) });
    uploader
      .upload(
        {
          name: 'twice',
          files: [
            { path: 'a', file },
            { path: 'a/b', file },
          ],
        },
        7,
      )
      .subscribe({ error: (e: unknown) => errors.push(e) });

    expect(errors.map((e) => uploadUserError(e).message)).toEqual([
      UPLOAD_MESSAGES.tooLarge,
      UPLOAD_MESSAGES.nameTooLong,
      UPLOAD_MESSAGES.emptyDirectory,
      fileConflictMessage('a'),
    ]);
    expect(prepare).not.toHaveBeenCalled();
  });
});
