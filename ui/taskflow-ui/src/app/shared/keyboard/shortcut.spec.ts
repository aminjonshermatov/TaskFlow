import { isCtrlShortcut, isEditable } from './shortcut';

const press = (init: KeyboardEventInit): KeyboardEvent => new KeyboardEvent('keydown', init);

describe('isCtrlShortcut', () => {
  it('matches the letter with Ctrl or Cmd and nothing else', () => {
    expect(isCtrlShortcut(press({ key: 'c', ctrlKey: true }), 'c')).toBe(true);
    expect(isCtrlShortcut(press({ key: 'C', metaKey: true }), 'c')).toBe(true);
    expect(isCtrlShortcut(press({ key: 'c' }), 'c')).toBe(false);
    expect(isCtrlShortcut(press({ key: 'C', ctrlKey: true, shiftKey: true }), 'c')).toBe(false);
  });

  it('uses the physical key in a layout without Latin letters, the letter in the others', () => {
    const nonLatin = String.fromCharCode(0x441);
    expect(isCtrlShortcut(press({ key: nonLatin, code: 'KeyC', ctrlKey: true }), 'c')).toBe(true);
    expect(isCtrlShortcut(press({ key: 'j', code: 'KeyC', ctrlKey: true }), 'c')).toBe(false);
  });
});

describe('isEditable', () => {
  it('tells fields from other elements', () => {
    expect(isEditable(document.createElement('textarea'))).toBe(true);
    expect(isEditable(document.createElement('div'))).toBe(false);
    const editor = document.createElement('div');
    editor.setAttribute('contenteditable', 'true');
    const line = editor.appendChild(document.createElement('span'));
    expect(isEditable(line)).toBe(true);
    expect(isEditable(null)).toBe(false);
  });
});
