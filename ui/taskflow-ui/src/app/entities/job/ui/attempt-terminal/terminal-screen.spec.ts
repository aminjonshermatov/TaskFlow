import { terminalKeyAction } from './terminal-screen';

describe('terminalKeyAction', () => {
  const key = (code: string, modifiers: Partial<KeyboardEvent> = {}) => ({
    code,
    ctrlKey: true,
    shiftKey: false,
    altKey: false,
    metaKey: false,
    ...modifiers,
  });

  it('copies on Ctrl+C only when something is selected, so that Ctrl+C still interrupts', () => {
    expect(terminalKeyAction(key('KeyC'), true)).toBe('copy');
    expect(terminalKeyAction(key('KeyC'), false)).toBeNull();
  });

  it('pastes on Ctrl+V and leaves on Ctrl+Shift+Up', () => {
    expect(terminalKeyAction(key('KeyV'), false)).toBe('paste');
    expect(terminalKeyAction(key('ArrowUp', { shiftKey: true }), false)).toBe('leave');
  });

  it('gives every other key to the shell', () => {
    expect(terminalKeyAction(key('KeyD'), true)).toBeNull();
    expect(terminalKeyAction(key('ArrowUp'), true)).toBeNull();
    expect(terminalKeyAction(key('KeyV', { altKey: true }), true)).toBeNull();
    expect(terminalKeyAction(key('Tab', { ctrlKey: false }), true)).toBeNull();
    expect(terminalKeyAction(key('KeyC', { ctrlKey: false }), true)).toBeNull();
  });
});
