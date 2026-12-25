import { Component, computed, inject, input, model, output, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import type { FormValueControl } from '@angular/forms/signals';
import { Api } from '@core/api/generated/api';
import { listJobTags } from '@core/api/generated/fn/jobs/list-job-tags';
import { BACKGROUND_REQUEST } from '@core/http/request-options';
import { catchError, debounceTime, distinctUntilChanged, of, switchMap } from 'rxjs';
import {
  MAX_TAGS,
  TAG_MAX_LENGTH,
  addTag,
  isValidTag,
  normalizeTag,
  removeTag,
} from '../model/job-tags';

export const SUGGEST_DEBOUNCE_MS = 150;
export const SUGGESTIONS = 10;

let nextId = 0;

@Component({
  selector: 'tf-job-tag-input',
  host: {
    class: 'tf-job-tag-input',
    '[class.tf-job-tag-input--invalid]': 'invalid() && touched()',
    '[class.tf-job-tag-input--disabled]': 'disabled()',
  },
  template: `
    @for (tag of value(); track tag) {
      <span class="tf-job-tag-input__chip">
        {{ tag }}
        <button
          type="button"
          class="tf-job-tag-input__remove"
          [disabled]="disabled()"
          (click)="remove(tag)"
          i18n-aria-label="@@jobTags.remove"
          aria-label="Убрать тег {{ tag }}"
        >
          ×
        </button>
      </span>
    }
    <input
      class="tf-job-tag-input__field"
      role="combobox"
      autocomplete="off"
      spellcheck="false"
      [attr.aria-autocomplete]="'list'"
      [attr.aria-label]="label()"
      [attr.aria-describedby]="describedBy()"
      [attr.aria-expanded]="open()"
      [attr.aria-controls]="listId"
      [attr.aria-activedescendant]="activeId()"
      [attr.maxlength]="tagMaxLength"
      [attr.aria-invalid]="typo()"
      [disabled]="disabled() || full()"
      [placeholder]="full() ? fullText : placeholder()"
      [value]="text()"
      (input)="onInput($event)"
      (focus)="focused.set(true)"
      (blur)="onBlur()"
      (keydown)="onKey($event)"
    />
    @if (open()) {
      <ul class="tf-job-tag-input__list" role="listbox" [id]="listId">
        @for (option of options(); track option.tag; let index = $index) {
          <li
            role="option"
            class="tf-job-tag-input__option"
            [class.tf-job-tag-input__option--active]="index === active()"
            [id]="listId + '-' + index"
            [attr.aria-selected]="index === active()"
            tabindex="-1"
            (mousedown)="onOptionDown($event, option.tag)"
          >
            <span>{{ option.tag }}</span>
            <span class="tf-job-tag-input__count">{{ option.count }}</span>
          </li>
        }
      </ul>
    }
  `,
  styles: `
    :host {
      position: relative;
      box-sizing: border-box;
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 0.25rem;
      min-height: 2.5rem;
      padding: 0.25rem 0.5rem;
      border: 1px solid var(--mat-sys-outline);
      border-radius: var(--mat-sys-corner-extra-small);
      background: var(--mat-sys-surface-container-lowest);
    }

    :host:focus-within {
      border-color: var(--mat-sys-primary);
      outline: 1px solid var(--mat-sys-primary);
    }

    :host(.tf-job-tag-input--invalid) {
      border-color: var(--mat-sys-error);
    }

    :host(.tf-job-tag-input--disabled) {
      opacity: 0.6;
    }

    .tf-job-tag-input__chip {
      display: inline-flex;
      align-items: center;
      gap: 0.125rem;
      padding: 0 0.25rem 0 0.5rem;
      border-radius: 999px;
      background: var(--mat-sys-secondary-container);
      color: var(--mat-sys-on-secondary-container);
      font: var(--mat-sys-label-large);
    }

    .tf-job-tag-input__remove {
      padding: 0 0.25rem;
      border: 0;
      background: none;
      color: inherit;
      font: inherit;
      cursor: pointer;
    }

    .tf-job-tag-input__field {
      flex: 1;
      min-width: 8rem;
      border: 0;
      outline: none;
      background: transparent;
      color: var(--mat-sys-on-surface);
      font: var(--mat-sys-body-large);
    }

    .tf-job-tag-input__field[aria-invalid='true'] {
      color: var(--mat-sys-error);
      text-decoration: underline wavy var(--mat-sys-error);
    }

    .tf-job-tag-input__list {
      position: absolute;
      top: calc(100% + 0.25rem);
      left: 0;
      z-index: 10;
      min-width: 14rem;
      max-height: 16rem;
      margin: 0;
      padding: 0.25rem 0;
      overflow-y: auto;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--mat-sys-corner-small);
      background: var(--mat-sys-surface-container);
      box-shadow: var(--mat-sys-level2);
      list-style: none;
    }

    .tf-job-tag-input__option {
      display: flex;
      justify-content: space-between;
      gap: 1rem;
      padding: 0.375rem 0.75rem;
      cursor: pointer;
    }

    .tf-job-tag-input__option--active {
      background: var(--mat-sys-secondary-container);
      color: var(--mat-sys-on-secondary-container);
    }

    .tf-job-tag-input__count {
      color: var(--mat-sys-on-surface-variant);
      font-variant-numeric: tabular-nums;
    }
  `,
})
export class JobTagInput implements FormValueControl<readonly string[]> {
  readonly value = model<readonly string[]>([]);
  readonly disabled = input(false);
  readonly invalid = input(false);
  readonly touched = input(false);
  readonly label = input('');
  readonly placeholder = input('');
  readonly describedBy = input<string | null>(null);
  readonly touch = output();

  private readonly api = inject(Api);

  protected readonly listId = `tf-job-tag-input-${String(nextId++)}`;
  protected readonly tagMaxLength = TAG_MAX_LENGTH;
  protected readonly fullText = $localize`:@@jobTags.full:Не больше ${MAX_TAGS}:max: тегов`;
  protected readonly text = signal('');
  protected readonly focused = signal(false);
  protected readonly active = signal(-1);
  protected readonly full = computed(() => this.value().length >= MAX_TAGS);
  protected readonly typo = computed(() => {
    const tag = normalizeTag(this.text());
    return tag !== '' && !isValidTag(tag);
  });

  private readonly suggestions = toSignal(
    toObservable(computed(() => (this.focused() ? normalizeTag(this.text()) : null))).pipe(
      debounceTime(SUGGEST_DEBOUNCE_MS),
      distinctUntilChanged(),
      switchMap((q) =>
        q === null
          ? of([])
          : this.api
              .invoke(
                listJobTags,
                { q: q === '' ? undefined : q, limit: SUGGESTIONS },
                BACKGROUND_REQUEST,
              )
              .pipe(catchError(() => of([]))),
      ),
    ),
    { initialValue: [] },
  );

  protected readonly options = computed(() => {
    const selected = this.value();
    return this.suggestions().filter((option) => !selected.includes(option.tag));
  });
  protected readonly open = computed(
    () => this.focused() && !this.full() && this.options().length > 0,
  );
  protected readonly activeId = computed(() =>
    this.open() && this.active() >= 0 ? `${this.listId}-${String(this.active())}` : null,
  );

  protected onInput(event: Event): void {
    const field = event.target as HTMLInputElement;
    const raw = field.value;
    if (/[\s,]$/.test(raw)) {
      this.commit(raw.slice(0, -1), field);
      return;
    }
    this.text.set(raw);
    this.active.set(-1);
  }

  protected onKey(event: KeyboardEvent): void {
    const count = this.options().length;
    switch (event.key) {
      case 'ArrowDown':
        if (count > 0) {
          event.preventDefault();
          this.active.set((this.active() + 1) % count);
        }
        break;
      case 'ArrowUp':
        if (count > 0) {
          event.preventDefault();
          this.active.set(this.active() <= 0 ? count - 1 : this.active() - 1);
        }
        break;
      case 'Enter': {
        const option = this.open() ? this.options()[this.active()] : undefined;
        if (option !== undefined || this.text().trim() !== '') {
          event.preventDefault();
          this.commit(option?.tag ?? this.text(), event.target as HTMLInputElement);
        }
        break;
      }
      case 'Escape':
        if (this.open()) {
          event.preventDefault();
          this.active.set(-1);
          this.focused.set(false);
        }
        break;
      case 'Backspace':
        if (this.text() === '' && this.value().length > 0) {
          this.remove(this.value()[this.value().length - 1] ?? '');
        }
        break;
    }
  }

  protected onBlur(): void {
    if (isValidTag(normalizeTag(this.text()))) {
      this.commit(this.text());
    }
    this.focused.set(false);
    this.active.set(-1);
    this.touch.emit();
  }

  protected onOptionDown(event: MouseEvent, tag: string): void {
    event.preventDefault();
    this.commit(tag);
  }

  protected remove(tag: string): void {
    this.value.set(removeTag(this.value(), tag));
  }

  private commit(raw: string, field?: HTMLInputElement): void {
    const tag = normalizeTag(raw);
    if (isValidTag(tag)) {
      this.value.set(addTag(this.value(), tag));
      this.text.set('');
    } else {
      this.text.set(tag === '' ? '' : raw);
    }
    if (field !== undefined) {
      field.value = this.text();
    }
    this.active.set(-1);
  }
}
