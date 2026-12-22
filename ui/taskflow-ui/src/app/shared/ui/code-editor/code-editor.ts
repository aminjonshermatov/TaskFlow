import { Component, ElementRef, inject, input, model, output, signal } from '@angular/core';
import type { FormValueControl } from '@angular/forms/signals';
import { MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { CodeMirrorView, type EditorFocus } from './code-mirror-view';
import {
  EDITOR_KEYMAPS,
  type EditorKeymap,
  EditorSettings,
  TAB_SIZES,
  type TabSize,
} from './editor-settings';

export const ESCAPE_TAB_WINDOW_MS = 2_000;

@Component({
  selector: 'tf-code-editor',
  imports: [CodeMirrorView, MatIcon, MatIconButton],
  host: {
    class: 'tf-code-editor',
    '[class.tf-code-editor--invalid]': 'invalid() && touched()',
    '[class.tf-code-editor--disabled]': 'disabled()',
  },
  template: `
    <div class="tf-code-editor__bar">
      @if (settingsOpen()) {
        <div
          class="tf-code-editor__settings"
          role="group"
          i18n-aria-label="@@codeEditor.settings"
          aria-label="Настройки редактора"
        >
          <label>
            <span i18n="@@codeEditor.tabSize">Ширина таба</span>
            <select (change)="setTabSize($event)">
              @for (size of tabSizes; track size) {
                <option [value]="size" [selected]="size === settings.value().tabSize">
                  {{ size }}
                </option>
              }
            </select>
          </label>
          <label>
            <span i18n="@@codeEditor.indent">Отступ</span>
            <select (change)="setIndent($event)">
              <option
                value="tabs"
                [selected]="settings.value().indentWithTabs"
                i18n="@@codeEditor.indent.tabs"
              >
                Табы
              </option>
              <option
                value="spaces"
                [selected]="!settings.value().indentWithTabs"
                i18n="@@codeEditor.indent.spaces"
              >
                Пробелы
              </option>
            </select>
          </label>
          <label>
            <span i18n="@@codeEditor.keymap">Раскладка</span>
            <select (change)="setKeymap($event)">
              @for (keymap of keymaps; track keymap) {
                <option [value]="keymap" [selected]="keymap === settings.value().keymap">
                  {{ keymapLabels[keymap] }}
                </option>
              }
            </select>
          </label>
          <label>
            <input
              type="checkbox"
              [checked]="settings.value().autocomplete"
              (change)="setAutocomplete($event)"
            />
            <span i18n="@@codeEditor.autocomplete">Автодополнение</span>
          </label>
        </div>
      }
      <button
        matIconButton
        type="button"
        class="tf-code-editor__toggle"
        i18n-aria-label="@@codeEditor.settingsToggle"
        aria-label="Настройки редактора"
        [attr.aria-expanded]="settingsOpen()"
        (click)="settingsOpen.set(!settingsOpen())"
      >
        <mat-icon svgIcon="tf:settings" />
      </button>
    </div>
    <div class="tf-code-editor__body">
      @defer (on immediate) {
        <tf-code-mirror
          [(value)]="value"
          [disabled]="disabled()"
          [label]="label()"
          [describedBy]="describedBy()"
          [focusAt]="fallbackFocus()"
          [settings]="settings.value()"
          (touch)="touch.emit()"
          (submitShortcut)="submitShortcut.emit()"
        />
      } @placeholder {
        <textarea
          class="tf-code-editor__fallback"
          spellcheck="false"
          [value]="value()"
          [disabled]="disabled()"
          [attr.aria-label]="label()"
          [attr.aria-describedby]="describedBy()"
          (input)="onFallbackInput($event)"
          (focus)="rememberFocus($event)"
          (select)="rememberFocus($event)"
          (keyup)="rememberFocus($event)"
          (click)="rememberFocus($event)"
          (blur)="onFallbackBlur()"
          (keydown.tab)="onFallbackTab($event)"
          (keydown.escape)="onFallbackEscape()"
          (keydown.control.enter)="onFallbackSubmit($event)"
          (keydown.meta.enter)="onFallbackSubmit($event)"
        ></textarea>
      }
    </div>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      min-height: 16rem;
      overflow: hidden;
      border: 1px solid var(--mat-sys-outline);
      border-radius: var(--mat-sys-corner-small);
      background: var(--mat-sys-surface-container-lowest);
    }

    :host:focus-within {
      border-color: var(--mat-sys-primary);
      outline: 1px solid var(--mat-sys-primary);
    }

    :host(.tf-code-editor--invalid) {
      border-color: var(--mat-sys-error);
    }

    :host(.tf-code-editor--disabled) {
      opacity: 0.6;
    }

    .tf-code-editor__bar {
      display: flex;
      align-items: center;
      justify-content: flex-end;
      gap: 0.5rem;
      padding: 0 0.25rem 0 0.75rem;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
      background: var(--mat-sys-surface-container-low);
    }

    .tf-code-editor__settings {
      display: flex;
      flex: 1;
      flex-wrap: wrap;
      align-items: center;
      gap: 0.25rem 1rem;
      font: var(--mat-sys-body-small);
    }

    .tf-code-editor__settings label {
      display: flex;
      align-items: center;
      gap: 0.375rem;
    }

    .tf-code-editor__settings select {
      padding: 0.125rem 0.25rem;
      border: 1px solid var(--mat-sys-outline);
      border-radius: var(--mat-sys-corner-extra-small);
      background: var(--mat-sys-surface-container-lowest);
      color: var(--mat-sys-on-surface);
      font: inherit;
    }

    .tf-code-editor__settings input {
      margin: 0;
      accent-color: var(--mat-sys-primary);
    }

    .tf-code-editor__toggle {
      --mat-icon-button-state-layer-size: 2rem;

      padding: 0.25rem;
    }

    .tf-code-editor__body {
      display: flex;
      flex: 1;
      flex-direction: column;
      min-height: 0;
    }

    .tf-code-editor__body > * {
      flex: 1;
    }

    .tf-code-editor__fallback {
      box-sizing: border-box;
      display: block;
      width: 100%;
      height: 100%;
      min-height: inherit;
      margin: 0;
      padding: 0.25rem 0.5rem 0.25rem 2.75rem;
      border: 0;
      outline: none;
      resize: none;
      background: transparent;
      color: var(--mat-sys-on-surface);
      font-family: var(--tf-font-mono);
      font-size: inherit;
      line-height: 1.5;
    }
  `,
})
export class CodeEditor implements FormValueControl<string> {
  readonly value = model('');
  readonly disabled = input(false);
  readonly invalid = input(false);
  readonly touched = input(false);
  readonly label = input('');
  readonly describedBy = input<string | null>(null);
  readonly touch = output();
  readonly submitShortcut = output();

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  protected readonly settings = inject(EditorSettings);
  protected readonly settingsOpen = signal(false);
  private escapeUntil = 0;
  protected readonly tabSizes = TAB_SIZES;
  protected readonly keymaps = EDITOR_KEYMAPS;
  protected readonly keymapLabels: Readonly<Record<EditorKeymap, string>> = {
    default: $localize`:@@codeEditor.keymap.default:Обычная`,
    vim: 'Vim',
    emacs: 'Emacs',
  };

  protected setTabSize(event: Event): void {
    const size = Number((event.target as HTMLSelectElement).value);
    const tabSize = TAB_SIZES.find((candidate): candidate is TabSize => candidate === size);
    if (tabSize !== undefined) {
      this.settings.update({ tabSize });
    }
  }

  protected setIndent(event: Event): void {
    this.settings.update({ indentWithTabs: (event.target as HTMLSelectElement).value === 'tabs' });
  }

  protected setKeymap(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    const keymap = EDITOR_KEYMAPS.find((candidate) => candidate === value);
    if (keymap !== undefined) {
      this.settings.update({ keymap });
    }
  }

  protected setAutocomplete(event: Event): void {
    this.settings.update({ autocomplete: (event.target as HTMLInputElement).checked });
  }

  focus(): void {
    this.host.querySelector<HTMLElement>('.cm-content, textarea')?.focus();
  }

  protected readonly fallbackFocus = signal<EditorFocus | null>(null);

  protected onFallbackInput(event: Event): void {
    this.value.set((event.target as HTMLTextAreaElement).value);
    this.rememberFocus(event);
  }

  protected rememberFocus(event: Event): void {
    const textarea = event.target as HTMLTextAreaElement;
    this.fallbackFocus.set({ start: textarea.selectionStart, end: textarea.selectionEnd });
  }

  protected onFallbackBlur(): void {
    this.fallbackFocus.set(null);
    this.touch.emit();
  }

  protected onFallbackEscape(): void {
    this.escapeUntil = Date.now() + ESCAPE_TAB_WINDOW_MS;
  }

  protected onFallbackTab(event: Event): void {
    if (Date.now() <= this.escapeUntil) {
      this.escapeUntil = 0;
      return;
    }
    event.preventDefault();
    const textarea = event.target as HTMLTextAreaElement;
    const { tabSize, indentWithTabs } = this.settings.value();
    textarea.setRangeText(
      indentWithTabs ? '\t' : ' '.repeat(tabSize),
      textarea.selectionStart,
      textarea.selectionEnd,
      'end',
    );
    this.value.set(textarea.value);
    this.rememberFocus(event);
  }

  protected onFallbackSubmit(event: Event): void {
    event.preventDefault();
    this.submitShortcut.emit();
  }
}
