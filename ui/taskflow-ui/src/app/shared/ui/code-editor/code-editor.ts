import {
  Component,
  DOCUMENT,
  ElementRef,
  Injector,
  Renderer2,
  afterNextRender,
  effect,
  inject,
  input,
  model,
  output,
  signal,
} from '@angular/core';
import type { FormValueControl } from '@angular/forms/signals';
import { MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { CodeMirrorView, type EditorFocus } from './code-mirror-view';
import {
  DEFAULT_COMMAND_TEMPLATE,
  EDITOR_KEYMAPS,
  type EditorKeymap,
  EditorSettings,
  TAB_SIZES,
  type TabSize,
} from './editor-settings';

export const ESCAPE_TAB_WINDOW_MS = 2_000;

let nextId = 0;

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
      <button
        matIconButton
        type="button"
        class="tf-code-editor__toggle"
        i18n-aria-label="@@codeEditor.settingsToggle"
        aria-label="Настройки редактора"
        [attr.aria-expanded]="settingsOpen()"
        [attr.aria-controls]="settingsId"
        (click)="toggleSettings()"
        (focusout)="onSettingsFocusOut($event)"
      >
        <mat-icon svgIcon="tf:settings" />
      </button>
      @if (settingsOpen()) {
        <div
          class="tf-code-editor__settings"
          [id]="settingsId"
          role="dialog"
          (keydown.escape)="closeSettings($event)"
          (focusout)="onSettingsFocusOut($event)"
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
          <label class="tf-code-editor__check">
            <input
              type="checkbox"
              [checked]="settings.value().autocomplete"
              (change)="setAutocomplete($event)"
            />
            <span i18n="@@codeEditor.autocomplete">Автодополнение</span>
          </label>
          <label class="tf-code-editor__template">
            <span i18n="@@codeEditor.template">Шаблон новой команды</span>
            <textarea
              rows="4"
              spellcheck="false"
              [value]="settings.value().template"
              (change)="setTemplate($event)"
            ></textarea>
          </label>
          <button
            type="button"
            class="tf-code-editor__template-reset"
            [disabled]="settings.value().template === defaultTemplate"
            (click)="resetTemplate()"
            i18n="@@codeEditor.templateReset"
          >
            Шаблон по умолчанию
          </button>
        </div>
      }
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
      --tf-code-editor-min-height: calc(12 * 1.5em);
      --tf-code-editor-max-height: 60vh;

      display: flex;
      flex-direction: column;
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

    :host {
      position: relative;
    }

    .tf-code-editor__settings {
      position: absolute;
      top: 2.25rem;
      right: 0.25rem;
      z-index: 10;
      display: grid;
      grid-template-columns: auto auto;
      gap: 0.5rem 1rem;
      align-items: center;
      padding: 0.75rem 1rem;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--mat-sys-corner-small);
      background: var(--mat-sys-surface-container);
      box-shadow: var(--mat-sys-level2);
      font: var(--mat-sys-body-small);
    }

    .tf-code-editor__settings label {
      display: contents;
    }

    .tf-code-editor__settings label.tf-code-editor__check {
      display: flex;
      grid-column: 1 / -1;
      align-items: center;
      gap: 0.375rem;
    }

    .tf-code-editor__settings select {
      justify-self: end;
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

    .tf-code-editor__settings label.tf-code-editor__template {
      display: flex;
      grid-column: 1 / -1;
      flex-direction: column;
      gap: 0.25rem;
    }

    .tf-code-editor__template textarea {
      box-sizing: border-box;
      width: 22rem;
      max-width: 70vw;
      padding: 0.25rem 0.5rem;
      border: 1px solid var(--mat-sys-outline);
      border-radius: var(--mat-sys-corner-extra-small);
      background: var(--mat-sys-surface-container-lowest);
      color: var(--mat-sys-on-surface);
      font-family: var(--tf-font-mono);
      font-size: inherit;
      line-height: 1.5;
      resize: vertical;
    }

    .tf-code-editor__template-reset {
      grid-column: 1 / -1;
      justify-self: start;
      padding: 0;
      border: 0;
      background: none;
      color: var(--mat-sys-primary);
      font: inherit;
      cursor: pointer;
    }

    .tf-code-editor__template-reset:disabled {
      color: var(--mat-sys-on-surface-variant);
      cursor: default;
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
      min-height: calc(var(--tf-code-editor-min-height) + 0.5rem);
      max-height: var(--tf-code-editor-max-height);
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
  protected readonly settingsId = `tf-code-editor-settings-${String(nextId++)}`;
  private escapeUntil = 0;
  private readonly injector = inject(Injector);
  private readonly document = inject(DOCUMENT);
  private readonly renderer = inject(Renderer2);
  protected readonly tabSizes = TAB_SIZES;
  protected readonly keymaps = EDITOR_KEYMAPS;
  protected readonly keymapLabels: Readonly<Record<EditorKeymap, string>> = {
    default: $localize`:@@codeEditor.keymap.default:Обычная`,
    vim: 'Vim',
    emacs: 'Emacs',
  };

  constructor() {
    effect((onCleanup) => {
      if (!this.settingsOpen()) {
        return;
      }
      const stop = this.renderer.listen(this.document, 'pointerdown', (event: Event) => {
        this.closeOnOutsidePointer(event);
      });
      onCleanup(stop);
    });
  }

  protected toggleSettings(): void {
    this.settingsOpen.update((open) => !open);
    if (this.settingsOpen()) {
      afterNextRender(
        () => {
          this.host.querySelector<HTMLElement>('.tf-code-editor__settings select')?.focus();
        },
        { injector: this.injector },
      );
    }
  }

  protected closeSettings(event: Event): void {
    event.stopPropagation();
    this.settingsOpen.set(false);
    this.host.querySelector<HTMLElement>('.tf-code-editor__toggle')?.focus();
  }

  protected onSettingsFocusOut(event: FocusEvent): void {
    const next = event.relatedTarget as Node | null;
    if (next !== null && !this.inSettings(next)) {
      this.settingsOpen.set(false);
    }
  }

  private inSettings(node: Node): boolean {
    const panel = this.host.querySelector('.tf-code-editor__settings');
    const toggle = this.host.querySelector('.tf-code-editor__toggle');
    return panel?.contains(node) === true || toggle?.contains(node) === true;
  }

  private closeOnOutsidePointer(event: Event): void {
    const target = event.target as Node | null;
    if (target !== null && !this.inSettings(target)) {
      this.settingsOpen.set(false);
    }
  }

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

  protected readonly defaultTemplate = DEFAULT_COMMAND_TEMPLATE;

  protected setTemplate(event: Event): void {
    this.settings.update({ template: (event.target as HTMLTextAreaElement).value });
  }

  protected resetTemplate(): void {
    this.settings.update({ template: DEFAULT_COMMAND_TEMPLATE });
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
