import { Component, computed, input } from '@angular/core';
import { type FieldTree, FormField } from '@angular/forms/signals';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { FieldErrors } from '@shared/forms/field-errors';
import { PARAM_ENV_PREFIX } from '@shared/params/param-env';
import { type JobSpecDraft, MAX_PARAMS } from '../model/job-spec';

@Component({
  selector: 'tf-job-params-fields',
  imports: [FieldErrors, FormField, MatButton, MatIcon, MatIconButton],
  host: { class: 'tf-job-params-fields' },
  template: `
    <section class="tf-job-params-fields__block" [attr.aria-labelledby]="idPrefix() + '-params'">
      <h2 class="tf-job-params-fields__title" [id]="idPrefix() + '-params'" i18n="@@jobSpec.params">
        Параметры
      </h2>
      @for (item of spec().params; track $index; let index = $index) {
        <div class="tf-job-params-fields__row">
          <input
            class="tf-job-params-fields__name tf-mono"
            type="text"
            spellcheck="false"
            i18n-aria-label="@@jobSpec.param.nameLabel"
            aria-label="Имя параметра"
            i18n-placeholder="@@jobSpec.param.namePlaceholder"
            placeholder="имя"
            [formField]="item.name"
            [attr.aria-describedby]="idPrefix() + '-param-' + index"
          />
          <input
            class="tf-job-params-fields__value tf-mono"
            type="text"
            spellcheck="false"
            i18n-aria-label="@@jobSpec.param.valueLabel"
            aria-label="Значение параметра"
            i18n-placeholder="@@jobSpec.param.valuePlaceholder"
            placeholder="значение"
            [formField]="item.value"
            [attr.aria-describedby]="idPrefix() + '-param-' + index"
          />
          <button
            matIconButton
            type="button"
            class="tf-job-params-fields__remove"
            i18n-aria-label="@@jobSpec.param.remove"
            aria-label="Убрать параметр"
            (click)="remove(index)"
          >
            <mat-icon svgIcon="tf:close" />
          </button>
        </div>
        <div [id]="idPrefix() + '-param-' + index">
          <tf-field-errors [field]="item.name" />
          <tf-field-errors [field]="item.value" />
        </div>
      }
      <button
        matButton
        type="button"
        class="tf-job-params-fields__add"
        [disabled]="full()"
        (click)="add()"
      >
        <mat-icon svgIcon="tf:add" />
        <span i18n="@@jobSpec.params.add">Добавить параметр</span>
      </button>
      <tf-field-errors [field]="spec().params" [id]="idPrefix() + '-params-errors'" />
      <p class="tf-job-params-fields__hint" i18n="@@jobSpec.params.hint">
        Команда получает их как {{ envPrefix }}&lt;имя&gt;; в текст команды значения не
        подставляются. У задачи шаблона значение задачи главнее одноимённого параметра шаблона.
      </p>
    </section>
  `,
  styles: `
    .tf-job-params-fields__block {
      display: flex;
      flex-direction: column;
      gap: 0.5rem;
    }

    .tf-job-params-fields__title {
      margin: 0;
      font: var(--mat-sys-title-medium);
    }

    .tf-job-params-fields__row {
      display: flex;
      align-items: center;
      gap: 0.5rem;
    }

    .tf-job-params-fields__name,
    .tf-job-params-fields__value {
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

    .tf-job-params-fields__name {
      flex: 0 1 12rem;
    }

    .tf-job-params-fields__value {
      flex: 1 1 auto;
    }

    .tf-job-params-fields__add {
      align-self: flex-start;
    }

    .tf-job-params-fields__hint {
      margin: 0;
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-small);
    }
  `,
})
export class JobParamsFields {
  readonly spec = input.required<FieldTree<JobSpecDraft>>();
  readonly idPrefix = input.required<string>();

  protected readonly envPrefix = PARAM_ENV_PREFIX;
  protected readonly full = computed(() => this.spec().params().value().length >= MAX_PARAMS);

  protected add(): void {
    this.spec()
      .params()
      .value.update((params) => [...params, { name: '', value: '' }]);
  }

  protected remove(index: number): void {
    this.spec()
      .params()
      .value.update((params) => params.filter((_, at) => at !== index));
  }
}
