import { Component, ElementRef, inject, input, model, output, signal } from '@angular/core';
import type { FormValueControl } from '@angular/forms/signals';
import { CodeMirrorView, type EditorFocus } from './code-mirror-view';

@Component({
  selector: 'tf-code-editor',
  imports: [CodeMirrorView],
  host: {
    class: 'tf-code-editor',
    '[class.tf-code-editor--invalid]': 'invalid() && touched()',
    '[class.tf-code-editor--disabled]': 'disabled()',
  },
  template: `
    @defer (on immediate) {
      <tf-code-mirror
        [(value)]="value"
        [disabled]="disabled()"
        [label]="label()"
        [describedBy]="describedBy()"
        [focusAt]="fallbackFocus()"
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
        (keydown.control.enter)="onFallbackSubmit($event)"
        (keydown.meta.enter)="onFallbackSubmit($event)"
      ></textarea>
    }
  `,
  styles: `
    :host {
      display: block;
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

  protected onFallbackSubmit(event: Event): void {
    event.preventDefault();
    this.submitShortcut.emit();
  }
}
