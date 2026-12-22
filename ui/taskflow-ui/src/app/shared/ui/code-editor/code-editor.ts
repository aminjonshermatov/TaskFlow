import { Component, ElementRef, inject, input, model, output } from '@angular/core';
import type { FormValueControl } from '@angular/forms/signals';
import { CodeMirrorView } from './code-mirror-view';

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
        (input)="onFallbackInput($event)"
        (blur)="touch.emit()"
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
  readonly touch = output();
  readonly submitShortcut = output();

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  focus(): void {
    this.host.querySelector<HTMLElement>('.cm-content, textarea')?.focus();
  }

  protected onFallbackInput(event: Event): void {
    this.value.set((event.target as HTMLTextAreaElement).value);
  }

  protected onFallbackSubmit(event: Event): void {
    event.preventDefault();
    this.submitShortcut.emit();
  }
}
