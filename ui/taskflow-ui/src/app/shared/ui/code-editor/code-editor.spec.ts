import { Component, signal } from '@angular/core';
import { DeferBlockBehavior, DeferBlockState, TestBed } from '@angular/core/testing';
import { EditorView } from '@codemirror/view';
import { CodeEditor } from './code-editor';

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
    TestBed.configureTestingModule({ deferBlockBehavior: DeferBlockBehavior.Manual });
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

  it('turns read-only when disabled', async () => {
    const { fixture, host, element } = await render();
    const [block] = await fixture.getDeferBlocks();
    await block?.render(DeferBlockState.Complete);

    host.disabled.set(true);
    await fixture.whenStable();

    expect(element.querySelector('.cm-content')?.getAttribute('contenteditable')).toBe('false');
  });
});
