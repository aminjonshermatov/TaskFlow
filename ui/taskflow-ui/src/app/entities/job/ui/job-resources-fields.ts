import { Component, DestroyRef, computed, inject, input, signal } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { MatProgressBar } from '@angular/material/progress-bar';
import type { PrepareSource } from '@entities/resource/data/prepare-protocol';
import {
  ResourceUploader,
  type UploadProgress,
  uploadUserError,
} from '@entities/resource/data/resource-uploader';
import { droppedItems, type PickedItem } from '@entities/resource/ui/add-resource';
import { droppedEntries, openAddResource } from '@entities/resource/ui/add-resource-dialog';
import { ErrorText, type UserError } from '@shared/ui/error-text';
import { type Subscription, asyncScheduler, filter, tap, throttleTime } from 'rxjs';
import { type FieldTree, FormField } from '@angular/forms/signals';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import type { Resource } from '@entities/resource/model/resource';
import {
  DEFAULT_INPUT_DIRECTORY,
  MAX_INPUTS,
  MAX_OUTPUTS,
} from '@entities/resource/model/resource-paths';
import { Api } from '@core/api/generated/api';
import { getResource } from '@core/api/generated/fn/resources/get-resource';
import { BACKGROUND_REQUEST } from '@core/http/request-options';
import { NumberPipe } from '@shared/format/number.pipe';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ResourcePicker } from '@entities/resource/ui/resource-picker';
import { FieldErrors } from '@shared/forms/field-errors';
import type { JobSpecDraft } from '../model/job-spec';

export const INPUT_UPLOAD_PROGRESS_MS = 100;

interface InputUpload {
  readonly percent: number;
  readonly checking: boolean;
  readonly error: UserError | null;
}

let nextUploadId = 0;

function withoutKey<T>(record: Readonly<Record<string, T>>, key: string): Record<string, T> {
  return Object.fromEntries(Object.entries(record).filter(([other]) => other !== key));
}

@Component({
  selector: 'tf-job-resources-fields',
  imports: [
    ErrorText,
    FieldErrors,
    FormField,
    MatButton,
    MatIcon,
    MatIconButton,
    MatProgressBar,
    NumberPipe,
    ResourcePicker,
  ],
  host: { class: 'tf-job-resources-fields' },
  template: `
    <section
      class="tf-job-resources-fields__block tf-job-resources-fields__block--inputs"
      [class.tf-job-resources-fields__block--drop]="dragging()"
      [attr.aria-labelledby]="idPrefix() + '-inputs'"
      (dragenter)="onDragOver($event)"
      (dragover)="onDragOver($event)"
      (dragleave)="onDragLeave($event)"
      (drop)="onDrop($event)"
    >
      <h2
        class="tf-job-resources-fields__title"
        [id]="idPrefix() + '-inputs'"
        i18n="@@jobSpec.inputs"
      >
        Входы
      </h2>
      @for (item of spec().inputs; track $index; let index = $index) {
        <div class="tf-job-resources-fields__row tf-job-resources-fields__row--input">
          <mat-icon svgIcon="tf:inventory_2" />
          <span class="tf-job-resources-fields__name" [title]="item.name().value()">{{
            item.name().value()
          }}</span>
          @if (item.files().value(); as files) {
            <span
              class="tf-job-resources-fields__count"
              i18n="@@jobSpec.input.files"
              >{files.length, plural,
                one {{{ files.length | tfNumber }} файл}
                few {{{ files.length | tfNumber }} файла}
                many {{{ files.length | tfNumber }} файлов}
                other {{{ files.length | tfNumber }} файла}
              }</span
            >
          }
          @if (item.uploadId().value(); as uploadId) {
            @if (uploads()[uploadId]; as upload) {
              @if (upload.error; as error) {
                <tf-error-text class="tf-job-resources-fields__upload-error" [error]="error" />
              } @else {
                <mat-progress-bar
                  class="tf-job-resources-fields__progress"
                  [mode]="upload.checking ? 'indeterminate' : 'determinate'"
                  [value]="upload.percent"
                />
                <span class="tf-job-resources-fields__percent">{{ upload.percent }}%</span>
              }
            }
          }
          <input
            class="tf-job-resources-fields__path tf-mono"
            type="text"
            spellcheck="false"
            i18n-aria-label="@@jobSpec.input.path"
            aria-label="Путь входа"
            [placeholder]="defaultPath"
            [formField]="item.path"
            [attr.aria-describedby]="idPrefix() + '-input-' + index"
          />
          <button
            matIconButton
            type="button"
            class="tf-job-resources-fields__remove"
            i18n-aria-label="@@jobSpec.input.remove"
            aria-label="Убрать вход"
            (click)="removeInput(index)"
          >
            <mat-icon svgIcon="tf:close" />
          </button>
        </div>
        <tf-field-errors [field]="item.path" [id]="idPrefix() + '-input-' + index" />
      }
      <div class="tf-job-resources-fields__add">
        <tf-resource-picker
          class="tf-job-resources-fields__picker"
          [disabled]="inputsFull()"
          i18n-label="@@jobSpec.inputs.pick"
          label="Добавить вход: поиск готового ресурса по имени"
          i18n-placeholder="@@jobSpec.inputs.placeholder"
          placeholder="Добавить вход — имя ресурса"
          (picked)="addInput($event)"
        />
        <button
          matButton="tonal"
          type="button"
          class="tf-job-resources-fields__upload"
          [disabled]="inputsFull()"
          (click)="uploadNew()"
        >
          <mat-icon svgIcon="tf:upload" />
          <span i18n="@@jobSpec.inputs.upload">Загрузить новый</span>
        </button>
      </div>
      <tf-field-errors [field]="spec().inputs" [id]="idPrefix() + '-inputs-errors'" />
      <p class="tf-job-resources-fields__hint" i18n="@@jobSpec.inputs.hint">
        Без пути файлы ресурса распакуются в inputs/. Файлы и папки можно перетащить сюда — они
        загрузятся новым ресурсом. Входы скачиваются до старта команды и доступны только на чтение;
        список — в $TASKFLOW_INPUTS.
      </p>
    </section>

    <section
      class="tf-job-resources-fields__block"
      [attr.aria-labelledby]="idPrefix() + '-outputs'"
    >
      <h2
        class="tf-job-resources-fields__title"
        [id]="idPrefix() + '-outputs'"
        i18n="@@jobSpec.outputs"
      >
        Выходы
      </h2>
      @for (item of spec().outputs; track $index; let index = $index) {
        <div class="tf-job-resources-fields__row tf-job-resources-fields__row--output">
          <input
            class="tf-job-resources-fields__output-name"
            type="text"
            spellcheck="false"
            i18n-aria-label="@@jobSpec.output.nameLabel"
            aria-label="Имя выхода"
            i18n-placeholder="@@jobSpec.output.namePlaceholder"
            placeholder="имя"
            [formField]="item.name"
            [attr.aria-describedby]="idPrefix() + '-output-' + index"
          />
          <input
            class="tf-job-resources-fields__path tf-mono"
            type="text"
            spellcheck="false"
            i18n-aria-label="@@jobSpec.output.pathLabel"
            aria-label="Путь выхода"
            i18n-placeholder="@@jobSpec.output.pathPlaceholder"
            placeholder="out/result"
            [formField]="item.path"
            [attr.aria-describedby]="idPrefix() + '-output-' + index"
          />
          <button
            matIconButton
            type="button"
            class="tf-job-resources-fields__remove"
            i18n-aria-label="@@jobSpec.output.remove"
            aria-label="Убрать выход"
            (click)="removeOutput(index)"
          >
            <mat-icon svgIcon="tf:close" />
          </button>
        </div>
        <div [id]="idPrefix() + '-output-' + index">
          <tf-field-errors [field]="item.name" />
          <tf-field-errors [field]="item.path" />
        </div>
      }
      <button
        matButton
        type="button"
        class="tf-job-resources-fields__add-output"
        [disabled]="outputsFull()"
        (click)="addOutput()"
      >
        <mat-icon svgIcon="tf:add" />
        <span i18n="@@jobSpec.outputs.add">Добавить выход</span>
      </button>
      <tf-field-errors [field]="spec().outputs" [id]="idPrefix() + '-outputs-errors'" />
      <p class="tf-job-resources-fields__hint" i18n="@@jobSpec.outputs.hint">
        Файл или каталог по этому пути загрузится после команды при любом результате; каталог —
        архивом tar.
      </p>
    </section>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: 1.5rem;
    }

    .tf-job-resources-fields__block {
      display: flex;
      flex-direction: column;
      gap: 0.5rem;
    }

    .tf-job-resources-fields__title {
      margin: 0;
      font: var(--mat-sys-title-medium);
    }

    .tf-job-resources-fields__row {
      display: flex;
      align-items: center;
      gap: 0.5rem;
    }

    .tf-job-resources-fields__name {
      flex: 0 1 14rem;
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
    }

    .tf-job-resources-fields__path,
    .tf-job-resources-fields__output-name {
      box-sizing: border-box;
      min-width: 0;
      min-height: 2.5rem;
      padding: 0.25rem 0.75rem;
      border: 1px solid var(--mat-sys-outline);
      border-radius: var(--mat-sys-corner-extra-small);
      background: var(--mat-sys-surface-container-lowest);
      color: var(--mat-sys-on-surface);
      font: var(--mat-sys-body-medium);

      &:focus-visible {
        border-color: var(--mat-sys-primary);
        outline: 1px solid var(--mat-sys-primary);
      }
    }

    .tf-job-resources-fields__block--inputs {
      margin: -0.5rem;
      padding: 0.5rem;
      border: 2px dashed transparent;
      border-radius: var(--mat-sys-corner-medium);
    }

    .tf-job-resources-fields__block--drop {
      border-color: var(--mat-sys-primary);
      background: var(--mat-sys-secondary-container);
    }

    .tf-job-resources-fields__add {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 0.5rem;
    }

    .tf-job-resources-fields__picker {
      flex: 1 1 16rem;
    }

    .tf-job-resources-fields__progress {
      flex: 0 1 8rem;
    }

    .tf-job-resources-fields__percent {
      font-variant-numeric: tabular-nums;
      color: var(--mat-sys-on-surface-variant);
    }

    .tf-job-resources-fields__upload-error {
      color: var(--mat-sys-error);
    }

    .tf-job-resources-fields__count {
      color: var(--mat-sys-on-surface-variant);
      white-space: nowrap;
    }

    .tf-job-resources-fields__path {
      flex: 1 1 12rem;
    }

    .tf-job-resources-fields__output-name {
      flex: 0 1 10rem;
    }

    .tf-job-resources-fields__add-output {
      align-self: flex-start;
    }

    .tf-job-resources-fields__hint {
      margin: 0;
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-small);
    }
  `,
})
export class JobResourcesFields {
  readonly spec = input.required<FieldTree<JobSpecDraft>>();
  readonly idPrefix = input.required<string>();

  protected readonly inputsFull = computed(() => this.spec().inputs().value().length >= MAX_INPUTS);
  protected readonly outputsFull = computed(
    () => this.spec().outputs().value().length >= MAX_OUTPUTS,
  );
  protected readonly defaultPath = DEFAULT_INPUT_DIRECTORY;

  private readonly api = inject(Api);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialog = inject(MatDialog);
  private readonly uploader = inject(ResourceUploader);
  private readonly running = new Map<string, Subscription>();

  protected readonly uploads = signal<Readonly<Record<string, InputUpload>>>({});
  protected readonly dragging = signal(false);

  constructor() {
    this.destroyRef.onDestroy(() => {
      for (const subscription of this.running.values()) {
        subscription.unsubscribe();
      }
      this.running.clear();
    });
  }

  protected uploadNew(items: readonly PickedItem[] = []): void {
    openAddResource(this.dialog, items)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(({ source, ttlDays }) => {
        this.startUpload(source, ttlDays);
      });
  }

  protected onDragOver(event: DragEvent): void {
    event.preventDefault();
    if (event.dataTransfer !== null) {
      event.dataTransfer.dropEffect = 'copy';
    }
    this.dragging.set(true);
  }

  protected onDragLeave(event: DragEvent): void {
    const target = event.currentTarget as HTMLElement;
    if (!(event.relatedTarget instanceof Node) || !target.contains(event.relatedTarget)) {
      this.dragging.set(false);
    }
  }

  protected onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(false);
    if (this.inputsFull()) {
      return;
    }
    void droppedItems(droppedEntries(event)).then((items) => {
      if (items.length > 0) {
        this.uploadNew(items);
      }
    });
  }

  private startUpload(source: PrepareSource, ttlDays: number): void {
    const uploadId = `upload-${String(++nextUploadId)}`;
    this.spec()
      .inputs()
      .value.update((inputs) => [
        ...inputs,
        {
          resourceId: '',
          name: source.name,
          files: source.files.map(({ path }) => path),
          path: '',
          uploadId,
        },
      ]);
    this.setUpload(uploadId, { percent: 0, checking: false, error: null });
    const subscription = this.uploader
      .upload(source, ttlDays)
      .pipe(
        tap((progress) => {
          if (progress.phase === 'checking') {
            this.setUpload(uploadId, { percent: 100, checking: true, error: null });
          } else if (progress.phase === 'done') {
            this.finishUpload(uploadId, progress.resource.id);
          }
        }),
        filter(
          (progress): progress is Extract<UploadProgress, { loaded: number }> =>
            progress.phase === 'preparing' || progress.phase === 'uploading',
        ),
        throttleTime(INPUT_UPLOAD_PROGRESS_MS, asyncScheduler, { leading: true, trailing: true }),
      )
      .subscribe({
        next: (progress) => {
          const percent =
            progress.total === 0
              ? 100
              : Math.min(100, Math.floor((progress.loaded / progress.total) * 100));
          if (this.running.has(uploadId)) {
            this.setUpload(uploadId, { percent, checking: false, error: null });
          }
        },
        error: (error: unknown) => {
          this.running.delete(uploadId);
          this.setUpload(uploadId, { percent: 0, checking: false, error: uploadUserError(error) });
        },
      });
    this.running.set(uploadId, subscription);
  }

  private finishUpload(uploadId: string, resourceId: string): void {
    this.running.delete(uploadId);
    this.uploads.update((uploads) => withoutKey(uploads, uploadId));
    this.spec()
      .inputs()
      .value.update((inputs) =>
        inputs.map((input) =>
          input.uploadId === uploadId ? { ...input, resourceId, uploadId: null } : input,
        ),
      );
  }

  private setUpload(uploadId: string, upload: InputUpload): void {
    this.uploads.update((uploads) => ({ ...uploads, [uploadId]: upload }));
  }

  protected addInput(resource: Resource): void {
    this.spec()
      .inputs()
      .value.update((inputs) => [
        ...inputs,
        {
          resourceId: resource.id,
          name: resource.name,
          files: resource.files,
          path: '',
          uploadId: null,
        },
      ]);
    if (resource.files !== null) {
      return;
    }
    this.api
      .invoke(getResource, { resourceId: resource.id }, BACKGROUND_REQUEST)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (loaded) => {
          this.spec()
            .inputs()
            .value.update((inputs) =>
              inputs.map((input) =>
                input.resourceId === loaded.id && input.files === null
                  ? { ...input, files: loaded.files }
                  : input,
              ),
            );
        },
        error: () => undefined,
      });
  }

  protected removeInput(index: number): void {
    const uploadId = this.spec().inputs().value()[index]?.uploadId ?? null;
    if (uploadId !== null) {
      this.running.get(uploadId)?.unsubscribe();
      this.running.delete(uploadId);
      this.uploads.update((uploads) => withoutKey(uploads, uploadId));
    }
    this.spec()
      .inputs()
      .value.update((inputs) => inputs.filter((_, at) => at !== index));
  }

  protected addOutput(): void {
    this.spec()
      .outputs()
      .value.update((outputs) => [...outputs, { name: '', path: '' }]);
  }

  protected removeOutput(index: number): void {
    this.spec()
      .outputs()
      .value.update((outputs) => outputs.filter((_, at) => at !== index));
  }
}
