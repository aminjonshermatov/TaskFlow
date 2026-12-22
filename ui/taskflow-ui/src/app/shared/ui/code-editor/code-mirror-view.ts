import { defaultKeymap, history, historyKeymap, indentLess, insertTab } from '@codemirror/commands';
import {
  HighlightStyle,
  StreamLanguage,
  bracketMatching,
  indentOnInput,
  indentUnit,
  syntaxHighlighting,
} from '@codemirror/language';
import { shell } from '@codemirror/legacy-modes/mode/shell';
import { Compartment, EditorState, Prec } from '@codemirror/state';
import {
  EditorView,
  drawSelection,
  highlightActiveLine,
  highlightActiveLineGutter,
  keymap,
  lineNumbers,
} from '@codemirror/view';
import {
  Component,
  type OnInit,
  DestroyRef,
  ElementRef,
  effect,
  inject,
  input,
  model,
  output,
  untracked,
} from '@angular/core';
import { tags } from '@lezer/highlight';

export interface EditorFocus {
  readonly start: number;
  readonly end: number;
}

const highlightStyle = HighlightStyle.define([
  { tag: tags.keyword, color: 'var(--tf-code-keyword)' },
  { tag: [tags.string, tags.special(tags.string)], color: 'var(--tf-code-string)' },
  { tag: tags.comment, color: 'var(--tf-code-comment)', fontStyle: 'italic' },
  { tag: [tags.variableName, tags.special(tags.variableName)], color: 'var(--tf-code-variable)' },
  { tag: [tags.number, tags.atom, tags.bool], color: 'var(--tf-code-number)' },
  { tag: [tags.operator, tags.punctuation], color: 'var(--tf-code-operator)' },
  {
    tag: [tags.standard(tags.variableName), tags.function(tags.variableName)],
    color: 'var(--tf-code-builtin)',
  },
]);

const theme = EditorView.theme({
  '&': {
    height: '100%',
    color: 'var(--mat-sys-on-surface)',
    backgroundColor: 'var(--mat-sys-surface-container-lowest)',
  },
  '&.cm-focused': { outline: 'none' },
  '.cm-scroller': { fontFamily: 'var(--tf-font-mono)', lineHeight: '1.5' },
  '.cm-content': { caretColor: 'var(--mat-sys-primary)' },
  '.cm-cursor, .cm-dropCursor': { borderLeftColor: 'var(--mat-sys-primary)' },
  '.cm-gutters': {
    color: 'var(--mat-sys-on-surface-variant)',
    backgroundColor: 'var(--mat-sys-surface-container-low)',
    borderRight: '1px solid var(--mat-sys-outline-variant)',
  },
  '.cm-activeLine': { backgroundColor: 'var(--tf-code-active-line)' },
  '.cm-activeLineGutter': { backgroundColor: 'var(--tf-code-active-line)' },
  '&.cm-focused .cm-selectionBackground, .cm-selectionBackground, ::selection': {
    backgroundColor: 'var(--tf-code-selection)',
  },
  '.cm-matchingBracket': { outline: '1px solid var(--mat-sys-outline)' },
});

@Component({
  selector: 'tf-code-mirror',
  host: { class: 'tf-code-mirror' },
  template: '',
  styles: `
    :host {
      display: block;
      height: 100%;
    }
  `,
})
export class CodeMirrorView implements OnInit {
  readonly value = model.required<string>();
  readonly disabled = input(false);
  readonly label = input('');
  readonly describedBy = input<string | null>(null);
  readonly focusAt = input<EditorFocus | null>(null);
  readonly touch = output();
  readonly submitShortcut = output();

  private readonly parent = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly editable = new Compartment();
  private readonly attributes = new Compartment();
  private view: EditorView | undefined;

  constructor() {
    effect(() => {
      const value = this.value();
      const view = this.view;
      const current = view?.state.doc.toString() ?? value;
      if (view !== undefined && value !== current) {
        view.dispatch({ changes: { from: 0, to: current.length, insert: value } });
      }
    });
    effect(() => {
      const editable = EditorView.editable.of(!this.disabled());
      const attributes = EditorView.contentAttributes.of(this.contentAttributes());
      this.view?.dispatch({
        effects: [this.editable.reconfigure(editable), this.attributes.reconfigure(attributes)],
      });
    });
    inject(DestroyRef).onDestroy(() => {
      this.view?.destroy();
    });
  }

  private contentAttributes(): Record<string, string> {
    const describedBy = this.describedBy();
    return describedBy === null
      ? { 'aria-label': this.label() }
      : { 'aria-label': this.label(), 'aria-describedby': describedBy };
  }

  ngOnInit(): void {
    this.view = untracked(
      () =>
        new EditorView({
          parent: this.parent,
          state: EditorState.create({
            doc: this.value(),
            extensions: [
              Prec.highest(
                keymap.of([
                  {
                    key: 'Mod-Enter',
                    run: () => {
                      this.submitShortcut.emit();
                      return true;
                    },
                  },
                ]),
              ),
              lineNumbers(),
              highlightActiveLineGutter(),
              history(),
              drawSelection(),
              indentOnInput(),
              indentUnit.of('\t'),
              bracketMatching(),
              highlightActiveLine(),
              StreamLanguage.define(shell),
              syntaxHighlighting(highlightStyle),
              keymap.of([
                { key: 'Tab', run: insertTab, shift: indentLess },
                ...defaultKeymap,
                ...historyKeymap,
              ]),
              theme,
              this.editable.of(EditorView.editable.of(!this.disabled())),
              this.attributes.of(EditorView.contentAttributes.of(this.contentAttributes())),
              EditorView.updateListener.of((update) => {
                if (update.docChanged) {
                  this.value.set(update.state.doc.toString());
                }
              }),
              EditorView.domEventHandlers({
                blur: () => {
                  this.touch.emit();
                },
              }),
            ],
          }),
        }),
    );
    const focusAt = untracked(this.focusAt);
    if (focusAt !== null) {
      const length = this.view.state.doc.length;
      this.view.dispatch({
        selection: { anchor: Math.min(focusAt.start, length), head: Math.min(focusAt.end, length) },
      });
      this.view.focus();
    }
  }
}
