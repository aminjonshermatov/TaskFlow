import { acceptCompletion, autocompletion, completionKeymap } from '@codemirror/autocomplete';
import {
  defaultKeymap,
  history,
  historyKeymap,
  indentLess,
  indentMore,
} from '@codemirror/commands';
import {
  HighlightStyle,
  bracketMatching,
  getIndentUnit,
  indentOnInput,
  indentString,
  indentUnit,
  syntaxHighlighting,
} from '@codemirror/language';
import {
  Compartment,
  EditorState,
  type Extension,
  Prec,
  type StateCommand,
} from '@codemirror/state';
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
import { bash, bashCompletions } from './bash';
import {
  DEFAULT_EDITOR_SETTINGS,
  type EditorKeymap,
  type EditorSettingsValue,
} from './editor-settings';

const insertIndent: StateCommand = ({ state, dispatch }) => {
  if (state.selection.ranges.some((range) => !range.empty)) {
    return indentMore({ state, dispatch });
  }
  dispatch(
    state.update(state.replaceSelection(indentString(state, getIndentUnit(state))), {
      scrollIntoView: true,
      userEvent: 'input',
    }),
  );
  return true;
};

function indentation(settings: EditorSettingsValue): Extension {
  return [
    EditorState.tabSize.of(settings.tabSize),
    indentUnit.of(settings.indentWithTabs ? '\t' : ' '.repeat(settings.tabSize)),
  ];
}

function completion(settings: EditorSettingsValue): Extension {
  return settings.autocomplete
    ? [
        autocompletion({ override: [bashCompletions], icons: false, defaultKeymap: false }),
        Prec.highest(keymap.of(completionKeymap.filter((binding) => binding.key !== 'Enter'))),
      ]
    : [];
}

async function loadKeymap(keymapName: EditorKeymap): Promise<Extension> {
  switch (keymapName) {
    case 'vim':
      return (await import('@replit/codemirror-vim')).vim();
    case 'emacs':
      return (await import('@replit/codemirror-emacs')).emacs();
    default:
      return [];
  }
}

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
    maxHeight: 'var(--tf-code-editor-max-height)',
    color: 'var(--mat-sys-on-surface)',
    backgroundColor: 'var(--mat-sys-surface-container-lowest)',
  },
  '&.cm-focused': { outline: 'none' },
  '.cm-scroller': { overflow: 'auto', fontFamily: 'var(--tf-font-mono)', lineHeight: '1.5' },
  '.cm-content, .cm-gutter': { minHeight: 'var(--tf-code-editor-min-height)' },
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
  '.cm-tooltip': {
    border: '1px solid var(--mat-sys-outline-variant)',
    borderRadius: 'var(--mat-sys-corner-extra-small)',
    backgroundColor: 'var(--mat-sys-surface-container)',
    color: 'var(--mat-sys-on-surface)',
  },
  '.cm-tooltip-autocomplete > ul': { fontFamily: 'var(--tf-font-mono)' },
  '.cm-tooltip-autocomplete > ul > li[aria-selected]': {
    backgroundColor: 'var(--mat-sys-secondary-container)',
    color: 'var(--mat-sys-on-secondary-container)',
  },
  '.cm-completionDetail': { color: 'var(--mat-sys-on-surface-variant)', fontStyle: 'normal' },
  '.cm-snippetField': { backgroundColor: 'var(--tf-code-selection)' },
  '.cm-panels': {
    backgroundColor: 'var(--mat-sys-surface-container-low)',
    color: 'var(--mat-sys-on-surface)',
  },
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
  readonly settings = input<EditorSettingsValue>(DEFAULT_EDITOR_SETTINGS);
  readonly touch = output();
  readonly submitShortcut = output();

  private readonly parent = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly editable = new Compartment();
  private readonly attributes = new Compartment();
  private readonly indentationSettings = new Compartment();
  private readonly completionSettings = new Compartment();
  private readonly keymapSettings = new Compartment();
  private keymapRequest = 0;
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
    effect(() => {
      const settings = this.settings();
      this.view?.dispatch({
        effects: [
          this.indentationSettings.reconfigure(indentation(settings)),
          this.completionSettings.reconfigure(completion(settings)),
        ],
      });
    });
    effect(() => {
      const keymapName = this.settings().keymap;
      const request = ++this.keymapRequest;
      void loadKeymap(keymapName).then((extension) => {
        if (request === this.keymapRequest) {
          this.view?.dispatch({ effects: this.keymapSettings.reconfigure(extension) });
        }
      });
    });
    inject(DestroyRef).onDestroy(() => {
      this.keymapRequest++;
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
            selection: { anchor: this.value().length },
            extensions: [
              this.keymapSettings.of([]),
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
              this.indentationSettings.of(indentation(this.settings())),
              bracketMatching(),
              highlightActiveLine(),
              bash(),
              syntaxHighlighting(highlightStyle),
              this.completionSettings.of(completion(this.settings())),
              keymap.of([
                {
                  key: 'Tab',
                  run: (view) => acceptCompletion(view) || insertIndent(view),
                  shift: indentLess,
                },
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
