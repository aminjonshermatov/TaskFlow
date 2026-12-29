import { Component, computed, inject, signal } from '@angular/core';
import { MatButton, MatIconButton } from '@angular/material/button';
import {
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatIcon } from '@angular/material/icon';
import type { PrepareSource } from '@entities/resource/data/prepare-protocol';
import { fileConflictMessage } from '@entities/resource/data/resource-uploader';
import { RESOURCE_NAME_MAX_LENGTH, RESOURCE_TTL_DAYS } from '@entities/resource/model/resource';
import { BytesPipe } from '@shared/format/bytes.pipe';
import { NumberPipe } from '@shared/format/number.pipe';
import {
  type PickedItem,
  addResourceProblem,
  pickedFiles,
  pickedFolder,
  resourceFilesOf,
} from './add-resource';

export interface AddResourceResult {
  readonly source: PrepareSource;
  readonly ttlDays: number;
}

export const ADD_RESOURCE_MESSAGES = {
  empty: $localize`:@@addResource.empty:Выберите файлы или папку.`,
  tooLarge: $localize`:@@addResource.tooLarge:Вместе больше 1 ГиБ — такой ресурс не загрузить.`,
  tooManyFiles: $localize`:@@addResource.tooManyFiles:Больше 10 000 файлов — такой ресурс не загрузить.`,
  name: $localize`:@@addResource.name:Имя — от 1 до 100 символов, без «/» и «\\».`,
} as const;

@Component({
  selector: 'tf-add-resource-dialog',
  imports: [
    BytesPipe,
    MatButton,
    MatDialogActions,
    MatDialogClose,
    MatDialogContent,
    MatDialogTitle,
    MatIcon,
    MatIconButton,
    NumberPipe,
  ],
  template: `
    <h2 mat-dialog-title i18n="@@addResource.title">Добавить ресурс</h2>
    <mat-dialog-content class="tf-add-resource">
      <p class="tf-add-resource__hint" i18n="@@addResource.hint">
        Файлы и папки уйдут одним архивом: файлы — в корень, папки — под своими именами. Job получит
        их в inputs/ (или в заданный путь).
      </p>
      <div class="tf-add-resource__pickers">
        <button matButton="tonal" type="button" (click)="filePicker.click()">
          <mat-icon svgIcon="tf:upload" />
          <span i18n="@@addResource.addFiles">Добавить файлы</span>
        </button>
        <button matButton="tonal" type="button" (click)="folderPicker.click()">
          <mat-icon svgIcon="tf:folder" />
          <span i18n="@@addResource.addFolder">Добавить папку</span>
        </button>
        <input
          #filePicker
          class="tf-add-resource__picker"
          type="file"
          multiple
          (change)="onFiles($event)"
        />
        <input
          #folderPicker
          class="tf-add-resource__picker"
          type="file"
          webkitdirectory
          (change)="onFolder($event)"
        />
      </div>

      @if (items().length > 0) {
        <ul class="tf-add-resource__items">
          @for (item of items(); track item.id) {
            <li class="tf-add-resource__item" [class.tf-add-resource__item--folder]="item.folder">
              <mat-icon [svgIcon]="item.folder ? 'tf:folder' : 'tf:description'" />
              <span class="tf-add-resource__item-name" [title]="item.name">{{ item.name }}</span>
              @if (item.folder) {
                <span
                  class="tf-add-resource__item-count"
                  i18n="@@addResource.folderFiles"
                  >{item.files.length, plural,
                    one {{{ item.files.length | tfNumber }} файл}
                    few {{{ item.files.length | tfNumber }} файла}
                    many {{{ item.files.length | tfNumber }} файлов}
                    other {{{ item.files.length | tfNumber }} файла}
                  }</span
                >
              }
              <button
                matIconButton
                type="button"
                class="tf-add-resource__remove"
                i18n-aria-label="@@addResource.remove"
                aria-label="Убрать"
                (click)="remove(item.id)"
              >
                <mat-icon svgIcon="tf:close" />
              </button>
            </li>
          }
        </ul>
        <p class="tf-add-resource__total">
          <span i18n="@@addResource.total">{fileCount(), plural,
            one {{{ fileCount() | tfNumber }} файл}
            few {{{ fileCount() | tfNumber }} файла}
            many {{{ fileCount() | tfNumber }} файлов}
            other {{{ fileCount() | tfNumber }} файла}
          }</span>
          · {{ totalSize() | tfBytes }}
        </p>
      }

      <label class="tf-add-resource__field">
        <span i18n="@@addResource.nameLabel">Имя ресурса</span>
        <input
          type="text"
          spellcheck="false"
          [attr.maxlength]="nameMaxLength"
          [value]="name()"
          (input)="onName($event)"
        />
      </label>
      <label class="tf-add-resource__field tf-add-resource__field--ttl">
        <span i18n="@@addResource.ttl">Хранить, дней</span>
        <input
          type="number"
          [min]="ttl.min"
          [max]="ttl.max"
          step="1"
          [value]="ttlDays()"
          (change)="onTtl($event)"
        />
      </label>

      @if (problemText(); as text) {
        <p class="tf-add-resource__problem" role="alert">{{ text }}</p>
      }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button matButton type="button" [mat-dialog-close]="undefined" i18n="@@addResource.cancel">
        Отмена
      </button>
      <button
        matButton="filled"
        type="button"
        class="tf-add-resource__submit"
        [disabled]="problem() !== null"
        (click)="submit()"
        i18n="@@addResource.submit"
      >
        Загрузить
      </button>
    </mat-dialog-actions>
  `,
  styles: `
    .tf-add-resource {
      display: flex;
      flex-direction: column;
      gap: 0.75rem;
      min-width: min(32rem, 80vw);
    }

    .tf-add-resource__hint,
    .tf-add-resource__total,
    .tf-add-resource__item-count {
      margin: 0;
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-medium);
    }

    .tf-add-resource__pickers {
      display: flex;
      flex-wrap: wrap;
      gap: 0.5rem;
    }

    .tf-add-resource__picker {
      display: none;
    }

    .tf-add-resource__items {
      display: grid;
      max-height: 14rem;
      margin: 0;
      padding: 0;
      overflow-y: auto;
      list-style: none;
    }

    .tf-add-resource__item {
      display: flex;
      align-items: center;
      gap: 0.5rem;
    }

    .tf-add-resource__item-name {
      flex: 1;
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
    }

    .tf-add-resource__field {
      display: flex;
      flex-direction: column;
      gap: 0.25rem;
      font: var(--mat-sys-body-medium);
    }

    .tf-add-resource__field input {
      box-sizing: border-box;
      padding: 0.5rem 0.75rem;
      border: 1px solid var(--mat-sys-outline);
      border-radius: var(--mat-sys-corner-extra-small);
      background: var(--mat-sys-surface-container-lowest);
      color: var(--mat-sys-on-surface);
      font: var(--mat-sys-body-large);
    }

    .tf-add-resource__field--ttl input {
      width: 6rem;
    }

    .tf-add-resource__problem {
      margin: 0;
      color: var(--mat-sys-error);
    }
  `,
})
export class AddResourceDialog {
  private readonly ref = inject<MatDialogRef<AddResourceDialog, AddResourceResult>>(MatDialogRef);

  protected readonly ttl = RESOURCE_TTL_DAYS;
  protected readonly nameMaxLength = RESOURCE_NAME_MAX_LENGTH;
  protected readonly items = signal<readonly PickedItem[]>([]);
  protected readonly ttlDays = signal<number>(RESOURCE_TTL_DAYS.default);
  private readonly typedName = signal<string | null>(null);

  protected readonly name = computed(() => this.typedName() ?? this.items()[0]?.name ?? '');
  protected readonly fileCount = computed(() => resourceFilesOf(this.items()).length);
  protected readonly totalSize = computed(() =>
    resourceFilesOf(this.items()).reduce((total, { file }) => total + file.size, 0),
  );
  protected readonly problem = computed(() => addResourceProblem(this.items(), this.name()));
  protected readonly problemText = computed(() => {
    const problem = this.problem();
    if (problem === null || (problem.kind === 'empty' && this.items().length === 0)) {
      return null;
    }
    return problem.kind === 'conflict'
      ? fileConflictMessage(problem.path)
      : ADD_RESOURCE_MESSAGES[problem.kind];
  });

  protected onFiles(event: Event): void {
    const input = event.target as HTMLInputElement;
    const picked = pickedFiles(Array.from(input.files ?? []));
    input.value = '';
    this.items.update((items) => [...items, ...picked]);
  }

  protected onFolder(event: Event): void {
    const input = event.target as HTMLInputElement;
    const folder = pickedFolder(Array.from(input.files ?? []));
    input.value = '';
    if (folder !== null) {
      this.items.update((items) => [...items, folder]);
    }
  }

  protected remove(id: string): void {
    this.items.update((items) => items.filter((item) => item.id !== id));
  }

  protected onName(event: Event): void {
    this.typedName.set((event.target as HTMLInputElement).value);
  }

  protected onTtl(event: Event): void {
    const input = event.target as HTMLInputElement;
    const value = Math.round(input.valueAsNumber);
    const days = Number.isFinite(value)
      ? Math.min(RESOURCE_TTL_DAYS.max, Math.max(RESOURCE_TTL_DAYS.min, value))
      : RESOURCE_TTL_DAYS.default;
    this.ttlDays.set(days);
    input.valueAsNumber = days;
  }

  protected submit(): void {
    if (this.problem() !== null) {
      return;
    }
    this.ref.close({
      source: { name: this.name().trim(), files: resourceFilesOf(this.items()) },
      ttlDays: this.ttlDays(),
    });
  }
}
