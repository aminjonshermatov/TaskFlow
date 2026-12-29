import {
  HttpClient,
  HttpEventType,
  HttpHeaders,
  HttpRequest,
  type HttpUploadProgressEvent,
} from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Api } from '@core/api/generated/api';
import { completeResourceUpload } from '@core/api/generated/fn/resources/complete-resource-upload';
import { createResource } from '@core/api/generated/fn/resources/create-resource';
import { deleteResource } from '@core/api/generated/fn/resources/delete-resource';
import type { ResourceUploadHttpResponse } from '@core/api/generated/models/resource-upload-http-response';
import { toUserError } from '@core/http/api-error';
import { BACKGROUND_REQUEST, SHOWS_OWN_ERRORS, requestContext } from '@core/http/request-options';
import type { UserError } from '@shared/ui/error-text';
import {
  type Observable,
  catchError,
  concat,
  concatMap,
  defer,
  filter,
  finalize,
  map,
  of,
  switchMap,
  tap,
  throwError,
} from 'rxjs';
import {
  RESOURCE_MAX_FILES,
  RESOURCE_MAX_SIZE_BYTES,
  RESOURCE_NAME_MAX_LENGTH,
  type Resource,
} from '../model/resource';
import { firstFileConflict } from '../model/resource-paths';
import type { PrepareSource } from './prepare-protocol';
import { PrepareFailedError, ResourcePreparer } from './resource-preparer';

export type UploadProgress =
  | { readonly phase: 'preparing' | 'uploading'; readonly loaded: number; readonly total: number }
  | { readonly phase: 'checking' }
  | { readonly phase: 'done'; readonly resource: Resource };

export const UPLOAD_MESSAGES = {
  tooLarge: $localize`:@@resourceUpload.tooLarge:Ресурс больше 1 ГиБ — такой не загрузить.`,
  nameTooLong: $localize`:@@resourceUpload.nameTooLong:Имя длиннее 100 символов — переименуйте файл или каталог.`,
  emptyDirectory: $localize`:@@resourceUpload.emptyDirectory:В каталоге нет файлов.`,
  tooManyFiles: $localize`:@@resourceUpload.tooManyFiles:В ресурсе больше 10 000 файлов — такой не загрузить.`,
  prepareFailed: $localize`:@@resourceUpload.prepareFailed:Не удалось прочитать файл в браузере.`,
  storageRejected: $localize`:@@resourceUpload.storageRejected:Хранилище не приняло файл. Повторите загрузку.`,
} as const;

export function fileConflictMessage(path: string): string {
  return $localize`:@@resourceUpload.conflict:Путь ${path}:path: выбран дважды или и как файл, и как папка.`;
}

export class UploadError extends Error {
  override readonly name = 'UploadError';

  constructor(readonly userError: UserError) {
    super(userError.message);
  }
}

const UPLOAD_REQUEST = requestContext({
  noRetry: true,
  silent: true,
  noGlobalError: true,
  noTrace: true,
});

export function uploadUserError(error: unknown): UserError {
  if (error instanceof UploadError) {
    return error.userError;
  }
  if (error instanceof PrepareFailedError) {
    return { message: UPLOAD_MESSAGES.prepareFailed, detail: error.message };
  }
  return toUserError(error);
}

function rejected(message: string): Observable<never> {
  return throwError(() => new UploadError({ message, detail: null }));
}

function sourceSize(source: PrepareSource): number {
  return source.files.reduce((total, { file }) => total + file.size, 0);
}

@Injectable({ providedIn: 'root' })
export class ResourceUploader {
  private readonly api = inject(Api);
  private readonly http = inject(HttpClient);
  private readonly preparer = inject(ResourcePreparer);

  upload(source: PrepareSource, ttlDays: number): Observable<UploadProgress> {
    return defer(() => {
      if (source.name.length > RESOURCE_NAME_MAX_LENGTH) {
        return rejected(UPLOAD_MESSAGES.nameTooLong);
      }
      if (source.files.length === 0) {
        return rejected(UPLOAD_MESSAGES.emptyDirectory);
      }
      if (source.files.length > RESOURCE_MAX_FILES) {
        return rejected(UPLOAD_MESSAGES.tooManyFiles);
      }
      const paths = source.files.map(({ path }) => path);
      const conflict = firstFileConflict(paths);
      if (conflict !== null) {
        return rejected(fileConflictMessage(conflict));
      }
      if (sourceSize(source) > RESOURCE_MAX_SIZE_BYTES) {
        return rejected(UPLOAD_MESSAGES.tooLarge);
      }

      let created: string | null = null;
      let completed = false;
      return this.preparer.prepare(source).pipe(
        concatMap((event): Observable<UploadProgress> => {
          if (event.type === 'progress') {
            return of({ phase: 'preparing', loaded: event.hashed, total: event.total });
          }
          if (event.blob.size > RESOURCE_MAX_SIZE_BYTES) {
            return rejected(UPLOAD_MESSAGES.tooLarge);
          }
          return this.api
            .invoke(
              createResource,
              {
                body: {
                  name: source.name,
                  files: paths,
                  size: event.blob.size,
                  sha256: event.sha256,
                  ttlDays,
                },
              },
              SHOWS_OWN_ERRORS,
            )
            .pipe(
              tap(({ resource }) => {
                created = resource.id;
              }),
              switchMap(({ resource, upload }) =>
                concat(
                  this.put(upload, event.blob),
                  of<UploadProgress>({ phase: 'checking' }),
                  this.api
                    .invoke(completeResourceUpload, { resourceId: resource.id }, SHOWS_OWN_ERRORS)
                    .pipe(
                      map((ready): UploadProgress => {
                        completed = true;
                        return { phase: 'done', resource: ready };
                      }),
                    ),
                ),
              ),
            );
        }),
        finalize(() => {
          if (created !== null && !completed) {
            this.api.invoke(deleteResource, { resourceId: created }, BACKGROUND_REQUEST).subscribe({
              error: () => undefined,
            });
          }
        }),
      );
    });
  }

  private put(upload: ResourceUploadHttpResponse, blob: Blob): Observable<UploadProgress> {
    const request = new HttpRequest('PUT', upload.url, blob, {
      headers: new HttpHeaders(upload.headers),
      reportUploadProgress: true,
      context: UPLOAD_REQUEST,
    });
    return this.http.request(request).pipe(
      filter(
        (event): event is HttpUploadProgressEvent => event.type === HttpEventType.UploadProgress,
      ),
      map((event): UploadProgress => ({
        phase: 'uploading',
        loaded: event.loaded,
        total: event.total ?? blob.size,
      })),
      catchError((error: unknown) =>
        throwError(
          () =>
            new UploadError({
              message: UPLOAD_MESSAGES.storageRejected,
              detail: toUserError(error).detail,
            }),
        ),
      ),
    );
  }
}
