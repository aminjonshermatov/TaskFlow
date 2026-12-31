import { InjectionToken } from '@angular/core';
import { FitAddon } from '@xterm/addon-fit';
import { type ITheme, Terminal } from '@xterm/xterm';

const FONT_FAMILY = "'JetBrains Mono Variable'";
const FONT_SIZE_PX = 13;
const SCROLLBACK_LINES = 5_000;

const ANSI_COLORS = [
  'black',
  'red',
  'green',
  'yellow',
  'blue',
  'magenta',
  'cyan',
  'white',
  'brightBlack',
  'brightRed',
  'brightGreen',
  'brightYellow',
  'brightBlue',
  'brightMagenta',
  'brightCyan',
  'brightWhite',
] as const satisfies readonly (keyof ITheme)[];

export interface TerminalSize {
  readonly columns: number;
  readonly rows: number;
}

export interface TerminalScreenEvents {
  readonly input: (data: Uint8Array<ArrayBuffer>) => void;
  readonly resize: (size: TerminalSize) => void;
  readonly leave: () => void;
}

export interface TerminalScreen {
  readonly size: TerminalSize;
  write(data: Uint8Array, shown: () => void): void;
  setActive(active: boolean): void;
  reset(): void;
  focus(): void;
  dispose(): void;
}

export type OpenTerminalScreen = (
  host: HTMLElement,
  events: TerminalScreenEvents,
) => Promise<TerminalScreen>;

export const OPEN_TERMINAL_SCREEN = new InjectionToken<OpenTerminalScreen>('OPEN_TERMINAL_SCREEN', {
  providedIn: 'root',
  factory: () => openXterm,
});

export type TerminalKeyAction = 'copy' | 'paste' | 'leave' | null;

export function terminalKeyAction(
  event: Pick<KeyboardEvent, 'code' | 'ctrlKey' | 'shiftKey' | 'altKey' | 'metaKey'>,
  hasSelection: boolean,
): TerminalKeyAction {
  if (!event.ctrlKey || event.altKey || event.metaKey) {
    return null;
  }
  if (event.shiftKey) {
    return event.code === 'ArrowUp' ? 'leave' : null;
  }
  if (event.code === 'KeyC' && hasSelection) {
    return 'copy';
  }
  return event.code === 'KeyV' ? 'paste' : null;
}

function themeOf(host: HTMLElement): ITheme {
  const style = getComputedStyle(host);
  const color = (name: string): string => style.getPropertyValue(name).trim();
  const foreground = color('--tf-log-stdout');
  const background = color('--tf-log-background');
  return {
    foreground,
    background,
    cursor: foreground,
    cursorAccent: background,
    selectionBackground: '#6cb6ff59',
    ...Object.fromEntries(
      ANSI_COLORS.map((name, index) => [name, color(`--tf-ansi-${String(index)}`)]),
    ),
  };
}

async function openXterm(host: HTMLElement, events: TerminalScreenEvents): Promise<TerminalScreen> {
  await document.fonts.load(`${String(FONT_SIZE_PX)}px ${FONT_FAMILY}`).catch(() => []);

  const terminal = new Terminal({
    cursorBlink: true,
    fontFamily: `${FONT_FAMILY}, monospace`,
    fontSize: FONT_SIZE_PX,
    scrollback: SCROLLBACK_LINES,
    theme: themeOf(host),
  });
  const fit = new FitAddon();
  terminal.loadAddon(fit);
  terminal.open(host);
  fit.fit();

  const encoder = new TextEncoder();
  terminal.onData((text) => {
    events.input(encoder.encode(text));
  });
  terminal.onBinary((text) => {
    events.input(Uint8Array.from(text, (char) => char.charCodeAt(0)));
  });
  terminal.onResize(({ cols, rows }) => {
    events.resize({ columns: cols, rows });
  });
  terminal.attachCustomKeyEventHandler((event) => {
    const action = terminalKeyAction(event, terminal.hasSelection());
    if (action === 'leave' && event.type === 'keydown') {
      event.preventDefault();
      events.leave();
    }
    if (action === 'copy' && event.type === 'keydown') {
      setTimeout(() => {
        terminal.clearSelection();
      });
    }
    return action === null;
  });

  let frame = 0;
  const observer = new ResizeObserver(() => {
    cancelAnimationFrame(frame);
    frame = requestAnimationFrame(() => {
      if (host.clientHeight > 0) {
        fit.fit();
      }
    });
  });
  observer.observe(host);

  return {
    get size() {
      return { columns: terminal.cols, rows: terminal.rows };
    },
    write: (data, shown) => {
      terminal.write(data, shown);
    },
    setActive: (active) => {
      terminal.options.disableStdin = !active;
      terminal.options.cursorBlink = active;
    },
    reset: () => {
      terminal.reset();
    },
    focus: () => {
      terminal.focus();
    },
    dispose: () => {
      observer.disconnect();
      cancelAnimationFrame(frame);
      terminal.dispose();
    },
  };
}
