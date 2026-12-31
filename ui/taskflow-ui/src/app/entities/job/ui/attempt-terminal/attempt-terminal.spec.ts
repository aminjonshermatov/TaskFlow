import { TestBed } from '@angular/core/testing';
import { APP_CONFIG } from '@core/config/app-config';
import { provideIcons } from '@core/icons/icons';
import { ACK_EVERY_BYTES, AttemptTerminal, TERMINAL_SOCKET } from './attempt-terminal';
import { TERMINAL_END_MESSAGES } from './terminal-end';
import {
  OPEN_TERMINAL_SCREEN,
  type TerminalScreen,
  type TerminalScreenEvents,
  type TerminalSize,
} from './terminal-screen';

const ID = '0194f3a2-0000-7000-8000-0000000000d1';

class FakeSocket {
  binaryType = 'blob';
  readyState: number = WebSocket.CONNECTING;
  onopen: (() => void) | null = null;
  onmessage: ((event: { data: ArrayBuffer }) => void) | null = null;
  onclose: ((event: { code: number; reason: string }) => void) | null = null;
  readonly sent: (string | Uint8Array)[] = [];
  readonly close = vi.fn();

  constructor(readonly url: string) {}

  send(data: string | Uint8Array): void {
    this.sent.push(data);
  }

  accept(): void {
    this.readyState = WebSocket.OPEN;
    this.onopen?.();
  }

  receive(text: string): void {
    this.onmessage?.({ data: new TextEncoder().encode(text).buffer });
  }

  end(reason: string, code = 1000): void {
    this.readyState = WebSocket.CLOSED;
    this.onclose?.({ code, reason });
  }
}

describe('AttemptTerminal', () => {
  let sockets: FakeSocket[];
  let size: TerminalSize;
  let events: TerminalScreenEvents;
  let written: string;
  let shown: (() => void)[];
  let screen: { [K in keyof TerminalScreen]: TerminalScreen[K] };
  let opening: Promise<unknown> | null;

  beforeEach(() => {
    sockets = [];
    size = { columns: 100, rows: 30 };
    written = '';
    shown = [];
    opening = null;
    screen = {
      get size() {
        return size;
      },
      write: vi.fn((data: Uint8Array, done: () => void) => {
        shown.push(done);
        written += new TextDecoder().decode(data);
      }),
      setActive: vi.fn(),
      reset: vi.fn(),
      focus: vi.fn(),
      dispose: vi.fn(),
    };
    Element.prototype.scrollIntoView = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        provideIcons(),
        { provide: APP_CONFIG, useValue: { apiBaseUrl: '' } },
        {
          provide: TERMINAL_SOCKET,
          useValue: (url: string) => {
            const socket = new FakeSocket(url);
            sockets.push(socket);
            return socket;
          },
        },
        {
          provide: OPEN_TERMINAL_SCREEN,
          useValue: async (_host: HTMLElement, handlers: TerminalScreenEvents) => {
            events = handlers;
            await opening;
            return screen;
          },
        },
      ],
    });
  });

  async function render(available = true) {
    const fixture = TestBed.createComponent(AttemptTerminal);
    fixture.componentRef.setInput('jobId', ID);
    fixture.componentRef.setInput('available', available);
    await fixture.whenStable();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  }

  const socket = (index = sockets.length - 1): FakeSocket => {
    const found = sockets[index];
    if (found === undefined) {
      throw new Error('no socket');
    }
    return found;
  };
  const state = (element: HTMLElement): string | undefined =>
    /tf-attempt-terminal--(\w+)/.exec(element.className)?.[1];
  const reopen = (element: HTMLElement) =>
    element.querySelector<HTMLButtonElement>('.tf-attempt-terminal__reopen');

  it('connects with the size of the screen and opens on the first bytes', async () => {
    const { fixture, element } = await render();
    let started = 0;
    fixture.componentInstance.started.subscribe(() => started++);

    expect(new URL(socket().url).protocol).toBe('ws:');
    expect(new URL(socket().url).pathname).toBe(`/api/jobs/${ID}/terminal`);
    expect(new URL(socket().url).search).toBe('?columns=100&rows=30');
    expect(socket().binaryType).toBe('arraybuffer');
    socket().accept();
    await fixture.whenStable();
    expect(state(element)).toBe('connecting');

    socket().receive('$ ');
    socket().receive('ls');
    await fixture.whenStable();

    expect(state(element)).toBe('open');
    expect(written).toBe('$ ls');
    expect(started).toBe(1);
    expect(reopen(element)).toBeNull();
  });

  it('does not render on output', async () => {
    const { fixture, element } = await render();
    socket().accept();
    socket().receive('$ ');
    await fixture.whenStable();
    const mutations = vi.fn();
    const observer = new MutationObserver(mutations);
    observer.observe(element, {
      subtree: true,
      childList: true,
      characterData: true,
      attributes: true,
    });

    for (let index = 0; index < 100; index++) {
      socket().receive('output\r\n');
      expect(fixture.isStable()).toBe(true);
    }
    await fixture.whenStable();

    expect(observer.takeRecords()).toEqual([]);
    expect(mutations).not.toHaveBeenCalled();
    observer.disconnect();
  });

  it('sends keys as bytes and sizes as JSON, and nothing before the socket is open', async () => {
    await render();
    const typed = new TextEncoder().encode('ls\r');

    events.input(typed);
    size = { columns: 120, rows: 40 };
    events.resize(size);
    expect(socket().sent).toEqual([]);

    socket().accept();
    events.input(typed);
    events.resize({ columns: 80, rows: 24 });

    expect(socket().sent).toEqual([
      '{"type":"resize","columns":120,"rows":40}',
      typed,
      '{"type":"resize","columns":80,"rows":24}',
    ]);
  });

  it('acknowledges output only after the screen has shown it', async () => {
    await render();
    const first = socket();
    first.accept();
    const part = 'x'.repeat(ACK_EVERY_BYTES / 2);

    first.receive(part);
    first.receive(part);
    first.receive('rest');
    expect(first.sent).toEqual([]);

    shown.splice(0).forEach((done) => {
      done();
    });
    expect(first.sent).toEqual([JSON.stringify({ type: 'ack', offset: ACK_EVERY_BYTES })]);
  });

  it('does not acknowledge the output of the previous shell to a new one', async () => {
    const { fixture, element } = await render();
    socket().accept();
    socket().receive('x'.repeat(ACK_EVERY_BYTES));
    socket().end('shell-exited');
    await fixture.whenStable();
    reopen(element)?.click();
    socket().accept();

    shown.splice(0).forEach((done) => {
      done();
    });

    expect(socket().sent).toEqual([]);
  });

  it('keeps the text after the end, shows the reason and starts a new shell on request', async () => {
    const { fixture, element } = await render();
    socket().accept();
    socket().receive('$ ');
    socket().end('shell-exited');
    await fixture.whenStable();

    expect(state(element)).toBe('closed');
    expect(element.querySelector('.tf-attempt-terminal__end')?.textContent.trim()).toBe(
      TERMINAL_END_MESSAGES['shell-exited'],
    );
    expect(element.querySelector('.tf-attempt-terminal__end--problem')).toBeNull();
    expect(screen.setActive).toHaveBeenLastCalledWith(false);
    expect(screen.reset).not.toHaveBeenCalled();

    reopen(element)?.click();
    await fixture.whenStable();

    expect(screen.reset).toHaveBeenCalledOnce();
    expect(sockets).toHaveLength(2);
    expect(state(element)).toBe('connecting');
    expect(screen.setActive).toHaveBeenLastCalledWith(true);
  });

  it('does not offer a new shell when the job is no longer running', async () => {
    const { fixture, element } = await render();
    socket().accept();
    socket().end('attempt-finished');
    fixture.componentRef.setInput('available', false);
    await fixture.whenStable();

    expect(state(element)).toBe('closed');
    expect(reopen(element)).toBeNull();
  });

  it.each([
    { accepted: false, reason: '', end: 'refused' },
    { accepted: true, reason: '', end: 'disconnected' },
    { accepted: true, reason: 'limit-reached', end: 'limit-reached' },
    { accepted: true, reason: 'something-new', end: 'failed' },
    { accepted: true, reason: 'refused', end: 'failed' },
  ] as const)(
    'shows $end as a problem (accepted: $accepted, reason: "$reason")',
    async ({ accepted, reason, end }) => {
      const { fixture, element } = await render();
      if (accepted) {
        socket().accept();
      }
      socket().end(reason, 1006);
      await fixture.whenStable();

      expect(element.querySelector('.tf-attempt-terminal__end--problem')?.textContent.trim()).toBe(
        TERMINAL_END_MESSAGES[end],
      );
    },
  );

  it('moves the focus to the close button when the keyboard leaves the terminal', async () => {
    const { fixture, element } = await render();
    document.body.append(element);
    let dismissed = 0;
    fixture.componentInstance.dismissed.subscribe(() => dismissed++);

    events.leave();

    expect(document.activeElement?.classList).toContain('tf-attempt-terminal__dismiss');
    (document.activeElement as HTMLElement).click();
    expect(dismissed).toBe(1);
  });

  it('closes the socket and the screen when it is destroyed', async () => {
    const { fixture } = await render();
    socket().accept();

    fixture.destroy();

    expect(socket().close).toHaveBeenCalledOnce();
    expect(socket().onclose).toBeNull();
    expect(screen.dispose).toHaveBeenCalledOnce();
  });

  it('opens no socket when it is destroyed while the screen is loading', async () => {
    let loaded: (value: unknown) => void = () => undefined;
    opening = new Promise((resolve) => {
      loaded = resolve;
    });
    const { fixture } = await render();

    fixture.destroy();
    loaded(null);

    await vi.waitFor(() => {
      expect(screen.dispose).toHaveBeenCalledOnce();
    });
    expect(sockets).toEqual([]);
  });
});
