import { Component, signal } from '@angular/core';
import { DeferBlockBehavior, DeferBlockState, TestBed } from '@angular/core/testing';
import { MatIconRegistry } from '@angular/material/icon';
import { DomSanitizer } from '@angular/platform-browser';
import { insertNewlineAndIndent } from '@codemirror/commands';
import { EditorView } from '@codemirror/view';
import { CodeEditor } from './code-editor';
import { EDITOR_SETTINGS_STORAGE, EditorSettings } from './editor-settings';

@Component({
  imports: [CodeEditor],
  template: `<tf-code-editor
    [label]="label"
    [(value)]="command"
    [disabled]="disabled()"
    (submitShortcut)="submits = submits + 1"
  />`,
})
class Host {
  readonly command = signal('echo hi');
  readonly disabled = signal(false);
  readonly label = 'Command';
  submits = 0;
}

describe('CodeEditor', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      deferBlockBehavior: DeferBlockBehavior.Manual,
      providers: [{ provide: EDITOR_SETTINGS_STORAGE, useValue: null }],
    });
    TestBed.inject(MatIconRegistry).addSvgIconLiteralInNamespace(
      'tf',
      'settings',
      TestBed.inject(DomSanitizer).bypassSecurityTrustHtml('<svg></svg>'),
    );
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  async function render() {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    return { fixture, host: fixture.componentInstance, element };
  }

  it('shows a textarea with the same value until the editor loads', async () => {
    const { fixture, host, element } = await render();
    const textarea = element.querySelector('textarea');

    expect(textarea?.value).toBe('echo hi');
    expect(textarea?.getAttribute('aria-label')).toBe('Command');

    if (textarea !== null) {
      textarea.value = 'echo bye';
      textarea.dispatchEvent(new Event('input'));
      textarea.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', ctrlKey: true }));
    }
    await fixture.whenStable();

    expect(host.command()).toBe('echo bye');
    expect(host.submits).toBe(1);
  });

  it('indents with Tab in the textarea too, and lets Escape then Tab leave it', async () => {
    const { fixture, host, element } = await render();
    const textarea = element.querySelector('textarea');
    if (textarea === null) {
      throw new Error('no textarea');
    }
    textarea.setSelectionRange(0, 0);

    const tab = new KeyboardEvent('keydown', { key: 'Tab', cancelable: true });
    textarea.dispatchEvent(tab);
    await fixture.whenStable();
    expect(tab.defaultPrevented).toBe(true);
    expect(host.command()).toBe('\techo hi');

    textarea.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    const leave = new KeyboardEvent('keydown', { key: 'Tab', cancelable: true });
    textarea.dispatchEvent(leave);
    expect(leave.defaultPrevented).toBe(false);
    expect(host.command()).toBe('\techo hi');
  });

  it('loads CodeMirror lazily and keeps the value in sync both ways', async () => {
    const { fixture, host, element } = await render();
    const [block] = await fixture.getDeferBlocks();
    await block?.render(DeferBlockState.Complete);

    const content = element.querySelector<HTMLElement>('.cm-content');
    expect(element.querySelector('textarea')).toBeNull();
    expect(content?.getAttribute('aria-label')).toBe('Command');
    const view = content === null ? null : EditorView.findFromDOM(content);
    expect(view?.state.doc.toString()).toBe('echo hi');

    view?.dispatch({ changes: { from: view.state.doc.length, insert: ' && ls' } });
    expect(host.command()).toBe('echo hi && ls');

    host.command.set('pwd');
    await fixture.whenStable();
    expect(view?.state.doc.toString()).toBe('pwd');
  });

  it('keeps focus and caret when CodeMirror replaces the textarea', async () => {
    const { fixture, element } = await render();
    document.body.append(element);
    const textarea = element.querySelector('textarea');
    textarea?.focus();
    textarea?.setSelectionRange(2, 4);
    textarea?.dispatchEvent(new Event('select'));

    const [block] = await fixture.getDeferBlocks();
    await block?.render(DeferBlockState.Complete);

    const content = element.querySelector<HTMLElement>('.cm-content');
    const view = content === null ? null : EditorView.findFromDOM(content);
    expect(view?.hasFocus).toBe(true);
    expect(view?.state.selection.main.from).toBe(2);
    expect(view?.state.selection.main.to).toBe(4);
    element.remove();
  });

  it('does not steal focus when the textarea was not focused', async () => {
    const { fixture, element } = await render();
    const [block] = await fixture.getDeferBlocks();
    await block?.render(DeferBlockState.Complete);

    const content = element.querySelector<HTMLElement>('.cm-content');
    expect(content === null ? null : EditorView.findFromDOM(content)?.hasFocus).toBe(false);
  });

  it('indents with Tab and lets the user leave with Escape, then Tab', async () => {
    const { fixture, host, element } = await render();
    const [block] = await fixture.getDeferBlocks();
    await block?.render(DeferBlockState.Complete);
    const content = element.querySelector<HTMLElement>('.cm-content');
    const view = content === null ? null : EditorView.findFromDOM(content);
    view?.dispatch({ selection: { anchor: 0 } });
    const press = (key: string, code: number, shiftKey = false): boolean => {
      const event = new KeyboardEvent('keydown', {
        key,
        shiftKey,
        bubbles: true,
        cancelable: true,
      });
      Object.defineProperty(event, 'keyCode', { value: code });
      return content?.dispatchEvent(event) ?? true;
    };

    expect(press('Tab', 9)).toBe(false);
    expect(host.command()).toBe('\techo hi');

    press('Tab', 9, true);
    expect(host.command()).toBe('echo hi');

    press('Escape', 27);
    expect(press('Tab', 9)).toBe(true);
    expect(host.command()).toBe('echo hi');
  });

  it('indents the line after then and moves fi back', async () => {
    const { fixture, host, element } = await render();
    const [block] = await fixture.getDeferBlocks();
    await block?.render(DeferBlockState.Complete);
    const content = element.querySelector<HTMLElement>('.cm-content');
    const view = content === null ? null : EditorView.findFromDOM(content);
    if (view === null) {
      throw new Error('no editor');
    }
    view.dispatch({ changes: { from: 0, to: view.state.doc.length, insert: 'if true; then' } });
    view.dispatch({ selection: { anchor: view.state.doc.length } });

    insertNewlineAndIndent(view);
    view.dispatch(view.state.replaceSelection('echo yes'));
    insertNewlineAndIndent(view);
    view.dispatch(
      view.state.update({
        changes: { from: view.state.selection.main.head, insert: 'fi' },
        selection: { anchor: view.state.selection.main.head + 2 },
        userEvent: 'input.type',
      }),
    );

    expect(host.command()).toBe('if true; then\n\techo yes\nfi');
  });

  it('follows the indentation settings', async () => {
    const { fixture, host, element } = await render();
    TestBed.inject(EditorSettings).update({ tabSize: 2, indentWithTabs: false });
    const [block] = await fixture.getDeferBlocks();
    await block?.render(DeferBlockState.Complete);
    const content = element.querySelector<HTMLElement>('.cm-content');
    const view = content === null ? null : EditorView.findFromDOM(content);
    view?.dispatch({ selection: { anchor: 0 } });

    const event = new KeyboardEvent('keydown', { key: 'Tab', bubbles: true, cancelable: true });
    Object.defineProperty(event, 'keyCode', { value: 9 });
    content?.dispatchEvent(event);

    expect(host.command()).toBe('  echo hi');
  });

  it('saves settings changed in the panel', async () => {
    const { fixture, element } = await render();
    element.querySelector<HTMLButtonElement>('.tf-code-editor__toggle')?.click();
    await fixture.whenStable();

    const selects = element.querySelectorAll<HTMLSelectElement>('.tf-code-editor__settings select');
    const keymap = selects[2];
    if (keymap !== undefined) {
      keymap.value = 'vim';
      keymap.dispatchEvent(new Event('change'));
    }

    expect(TestBed.inject(EditorSettings).value().keymap).toBe('vim');
  });

  it('opens settings next to the gear and closes them with Escape or a click outside', async () => {
    const { fixture, element } = await render();
    document.body.append(element);
    const toggle = element.querySelector<HTMLButtonElement>('.tf-code-editor__toggle');
    const panel = (): HTMLElement | null => element.querySelector('.tf-code-editor__settings');

    toggle?.click();
    await fixture.whenStable();
    expect(panel()?.getAttribute('role')).toBe('dialog');
    expect(toggle?.getAttribute('aria-expanded')).toBe('true');

    panel()?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    await fixture.whenStable();
    expect(panel()).toBeNull();
    expect(document.activeElement).toBe(toggle);

    toggle?.click();
    await fixture.whenStable();
    document.body.dispatchEvent(new Event('pointerdown', { bubbles: true }));
    await fixture.whenStable();
    expect(panel()).toBeNull();

    toggle?.click();
    await fixture.whenStable();
    const outside = document.createElement('button');
    document.body.append(outside);
    panel()?.dispatchEvent(new FocusEvent('focusout', { bubbles: true, relatedTarget: outside }));
    await fixture.whenStable();
    expect(panel()).toBeNull();
    outside.remove();
    element.remove();
  });

  it('turns read-only when disabled', async () => {
    const { fixture, host, element } = await render();
    const [block] = await fixture.getDeferBlocks();
    await block?.render(DeferBlockState.Complete);

    host.disabled.set(true);
    await fixture.whenStable();

    expect(element.querySelector('.cm-content')?.getAttribute('contenteditable')).toBe('false');
  });

  it('listens to clicks on the page only while the settings panel is open', async () => {
    const added = vi.spyOn(document, 'addEventListener');
    const removed = vi.spyOn(document, 'removeEventListener');
    const pointerListeners = (calls: readonly (readonly unknown[])[]): number =>
      calls.filter(([type]) => type === 'pointerdown').length;
    const { fixture, element } = await render();
    const toggle = element.querySelector<HTMLButtonElement>('.tf-code-editor__toggle');

    expect(pointerListeners(added.mock.calls)).toBe(0);

    toggle?.click();
    await fixture.whenStable();
    expect(pointerListeners(added.mock.calls)).toBe(1);
    expect(pointerListeners(removed.mock.calls)).toBe(0);

    document.body.dispatchEvent(new Event('pointerdown', { bubbles: true }));
    await fixture.whenStable();
    expect(element.querySelector('.tf-code-editor__settings')).toBeNull();
    expect(pointerListeners(removed.mock.calls)).toBe(1);
    expect(pointerListeners(added.mock.calls)).toBe(1);
  });
});
