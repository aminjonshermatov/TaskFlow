const LATIN_LETTER = /^[a-z]$/;

export function isCtrlShortcut(event: KeyboardEvent, letter: string): boolean {
  if (!(event.ctrlKey || event.metaKey) || event.altKey || event.shiftKey) {
    return false;
  }
  const key = event.key.toLowerCase();
  return LATIN_LETTER.test(key) ? key === letter : event.code === `Key${letter.toUpperCase()}`;
}

export function isEditable(target: EventTarget | null): boolean {
  return (
    target instanceof Element &&
    target.closest('input, textarea, select, [contenteditable="true"]') !== null
  );
}
