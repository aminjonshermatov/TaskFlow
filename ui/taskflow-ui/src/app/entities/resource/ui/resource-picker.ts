import { Component, computed, inject, input, output, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { MatIcon } from '@angular/material/icon';
import { Api } from '@core/api/generated/api';
import { listResources } from '@core/api/generated/fn/resources/list-resources';
import { BACKGROUND_REQUEST } from '@core/http/request-options';
import { BytesPipe } from '@shared/format/bytes.pipe';
import { catchError, debounceTime, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import type { Resource } from '../model/resource';

export const PICKER_DEBOUNCE_MS = 150;
export const PICKER_OPTIONS = 10;

let nextId = 0;

@Component({
  selector: 'tf-resource-picker',
  imports: [BytesPipe, MatIcon],
  host: { class: 'tf-resource-picker' },
  template: `
    <input
      class="tf-resource-picker__field"
      role="combobox"
      autocomplete="off"
      spellcheck="false"
      maxlength="100"
      [attr.aria-autocomplete]="'list'"
      [attr.aria-label]="label()"
      [attr.aria-expanded]="open()"
      [attr.aria-controls]="listId"
      [attr.aria-activedescendant]="activeId()"
      [disabled]="disabled()"
      [placeholder]="placeholder()"
      [value]="text()"
      (input)="onInput($event)"
      (focus)="focused.set(true)"
      (blur)="onBlur()"
      (keydown)="onKey($event)"
    />
    @if (open()) {
      <ul class="tf-resource-picker__list" role="listbox" [id]="listId">
        @for (option of options(); track option.id; let index = $index) {
          <li
            role="option"
            class="tf-resource-picker__option"
            [class.tf-resource-picker__option--active]="index === active()"
            [id]="listId + '-' + index"
            [attr.aria-selected]="index === active()"
            tabindex="-1"
            (mousedown)="onOptionDown($event, option)"
          >
            <mat-icon [svgIcon]="option.kind === 'directory' ? 'tf:folder' : 'tf:description'" />
            <span class="tf-resource-picker__name">{{ option.name }}</span>
            <span class="tf-resource-picker__size">{{ option.size | tfBytes }}</span>
          </li>
        }
      </ul>
    }
  `,
  styles: `
    :host {
      position: relative;
      display: block;
    }

    .tf-resource-picker__field {
      box-sizing: border-box;
      width: 100%;
      min-height: 2.5rem;
      padding: 0.25rem 0.75rem;
      border: 1px solid var(--mat-sys-outline);
      border-radius: var(--mat-sys-corner-extra-small);
      background: var(--mat-sys-surface-container-lowest);
      color: var(--mat-sys-on-surface);
      font: var(--mat-sys-body-large);

      &:focus-visible {
        border-color: var(--mat-sys-primary);
        outline: 1px solid var(--mat-sys-primary);
      }
    }

    .tf-resource-picker__list {
      position: absolute;
      top: calc(100% + 0.25rem);
      left: 0;
      right: 0;
      z-index: 10;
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

    .tf-resource-picker__option {
      display: flex;
      align-items: center;
      gap: 0.5rem;
      padding: 0.375rem 0.75rem;
      cursor: pointer;
    }

    .tf-resource-picker__option--active {
      background: var(--mat-sys-secondary-container);
      color: var(--mat-sys-on-secondary-container);
    }

    .tf-resource-picker__name {
      flex: 1;
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
    }

    .tf-resource-picker__size {
      color: var(--mat-sys-on-surface-variant);
      font-variant-numeric: tabular-nums;
    }
  `,
})
export class ResourcePicker {
  readonly label = input('');
  readonly placeholder = input('');
  readonly disabled = input(false);
  readonly picked = output<Resource>();

  private readonly api = inject(Api);

  protected readonly listId = `tf-resource-picker-${String(nextId++)}`;
  protected readonly text = signal('');
  protected readonly focused = signal(false);
  protected readonly active = signal(-1);

  private readonly found = toSignal(
    toObservable(computed(() => (this.focused() ? this.text().trim() : null))).pipe(
      debounceTime(PICKER_DEBOUNCE_MS),
      distinctUntilChanged(),
      switchMap((q) =>
        q === null
          ? of<readonly Resource[]>([])
          : this.api
              .invoke(
                listResources,
                { status: 'ready', limit: PICKER_OPTIONS, ...(q === '' ? {} : { q }) },
                BACKGROUND_REQUEST,
              )
              .pipe(
                map((page): readonly Resource[] => page.items),
                catchError(() => of<readonly Resource[]>([])),
              ),
      ),
    ),
    { initialValue: [] as readonly Resource[] },
  );

  protected readonly options = this.found;
  protected readonly open = computed(() => this.focused() && this.options().length > 0);
  protected readonly activeId = computed(() =>
    this.open() && this.active() >= 0 ? `${this.listId}-${String(this.active())}` : null,
  );

  protected onInput(event: Event): void {
    this.text.set((event.target as HTMLInputElement).value);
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
        const option = this.open() ? this.options()[Math.max(0, this.active())] : undefined;
        if (option !== undefined) {
          event.preventDefault();
          this.pick(option, event.target as HTMLInputElement);
        }
        break;
      }
      case 'Escape':
        if (this.open()) {
          event.preventDefault();
          this.focused.set(false);
          this.active.set(-1);
        }
        break;
    }
  }

  protected onBlur(): void {
    this.focused.set(false);
    this.active.set(-1);
  }

  protected onOptionDown(event: MouseEvent, option: Resource): void {
    event.preventDefault();
    this.pick(option);
  }

  private pick(option: Resource, field?: HTMLInputElement): void {
    this.picked.emit(option);
    this.text.set('');
    if (field !== undefined) {
      field.value = '';
    }
    this.active.set(-1);
  }
}
