import { Component, DestroyRef, computed, inject, input } from '@angular/core';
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

@Component({
  selector: 'tf-job-resources-fields',
  imports: [FieldErrors, FormField, MatButton, MatIcon, MatIconButton, NumberPipe, ResourcePicker],
  host: { class: 'tf-job-resources-fields' },
  template: `
    <section class="tf-job-resources-fields__block" [attr.aria-labelledby]="idPrefix() + '-inputs'">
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
      <tf-resource-picker
        class="tf-job-resources-fields__picker"
        [disabled]="inputsFull()"
        i18n-label="@@jobSpec.inputs.pick"
        label="Добавить вход: поиск готового ресурса по имени"
        i18n-placeholder="@@jobSpec.inputs.placeholder"
        placeholder="Добавить вход — имя ресурса"
        (picked)="addInput($event)"
      />
      <tf-field-errors [field]="spec().inputs" [id]="idPrefix() + '-inputs-errors'" />
      <p class="tf-job-resources-fields__hint" i18n="@@jobSpec.inputs.hint">
        Без пути файлы ресурса распакуются в inputs/. Входы скачиваются до старта команды и доступны
        только на чтение; список — в $TASKFLOW_INPUTS.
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

  protected addInput(resource: Resource): void {
    this.spec()
      .inputs()
      .value.update((inputs) => [
        ...inputs,
        { resourceId: resource.id, name: resource.name, files: resource.files, path: '' },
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
