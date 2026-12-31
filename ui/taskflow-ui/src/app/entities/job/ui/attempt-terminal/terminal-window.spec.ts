import { TestBed } from '@angular/core/testing';
import { APP_CONFIG } from '@core/config/app-config';
import { provideIcons } from '@core/icons/icons';
import { EMPTY } from 'rxjs';
import { JobEvents } from '../../data/job-events';
import { JobsStore } from '../../data/jobs.store';
import { jobFixture } from '../../testing/job-fixtures';
import { TERMINAL_SOCKET } from './attempt-terminal';
import { OPEN_TERMINAL_SCREEN } from './terminal-screen';
import { KEYBOARD_STEP_PX } from './terminal-window';
import { TerminalWindowHost } from './terminal-window-host';
import {
  TERMINAL_WINDOW_KEY,
  TERMINAL_WINDOW_STORAGE,
  type TerminalWindowState,
  TerminalWindows,
} from './terminal-windows';

const A = '0194f3a2-0000-7000-8000-0000000000e1';
const B = '0194f3a2-0000-7000-8000-0000000000e2';

interface FakeSocket {
  readonly url: string;
  readyState: number;
  onopen: (() => void) | null;
  onmessage: ((event: { data: ArrayBuffer }) => void) | null;
  onclose: ((event: { reason: string }) => void) | null;
  readonly close: () => void;
}

describe('TerminalWindowHost', () => {
  let sockets: FakeSocket[];
  let focus: ReturnType<typeof vi.fn>;
  let windows: TerminalWindows;

  beforeEach(() => {
    localStorage.clear();
    window.innerWidth = 1280;
    window.innerHeight = 720;
    sockets = [];
    focus = vi.fn();
    HTMLElement.prototype.setPointerCapture = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        provideIcons(),
        { provide: APP_CONFIG, useValue: { apiBaseUrl: '' } },
        { provide: JobEvents, useValue: { batches$: EMPTY } },
        {
          provide: TERMINAL_SOCKET,
          useValue: (url: string) => {
            const socket: FakeSocket = {
              url,
              readyState: WebSocket.OPEN,
              onopen: null,
              onmessage: null,
              onclose: null,
              close: vi.fn(),
            };
            sockets.push(socket);
            return socket;
          },
        },
        {
          provide: OPEN_TERMINAL_SCREEN,
          useValue: () =>
            Promise.resolve({
              size: { columns: 80, rows: 24 },
              write: vi.fn(),
              setActive: vi.fn(),
              reset: vi.fn(),
              focus,
              dispose: vi.fn(),
            }),
        },
      ],
    });
    windows = TestBed.inject(TerminalWindows);
    TestBed.inject(JobsStore).upsert([
      jobFixture({ id: A, status: 'running' }),
      jobFixture({ id: B, status: 'running' }),
    ]);
  });

  async function render(...jobs: string[]) {
    const fixture = TestBed.createComponent(TerminalWindowHost);
    for (const job of jobs) {
      windows.open(job, job);
    }
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    const all = (): HTMLElement[] => [
      ...element.querySelectorAll<HTMLElement>('tf-terminal-window'),
    ];
    const at = (index: number): HTMLElement => {
      const found = all()[index];
      if (found === undefined) {
        throw new Error('no window');
      }
      return found;
    };
    const click = async (index: number, control: string): Promise<void> => {
      at(index).querySelector<HTMLElement>(`.tf-terminal-window__${control}`)?.click();
      await fixture.whenStable();
    };
    return { fixture, all, at, click };
  }

  const state = (jobId: string): TerminalWindowState => {
    const found = windows.all().find((candidate) => candidate.jobId === jobId);
    if (found === undefined) {
      throw new Error('no window state');
    }
    return found;
  };

  const pointer = (type: string, x: number, y: number): PointerEvent =>
    new PointerEvent(type, { bubbles: true, button: 0, clientX: x, clientY: y, pointerId: 1 });

  function drag(handle: Element | null, dx: number, dy: number): void {
    handle?.dispatchEvent(pointer('pointerdown', 10, 10));
    handle?.dispatchEvent(pointer('pointermove', 10 + dx / 2, 10 + dy / 2));
    handle?.dispatchEvent(pointer('pointermove', 10 + dx, 10 + dy));
    handle?.dispatchEvent(pointer('lostpointercapture', 10 + dx, 10 + dy));
  }

  it('drags by the title bar, remembers the place and keeps the session', async () => {
    const { fixture, at } = await render(A);
    const before = state(A).rect;
    const bar = at(0).querySelector('.tf-terminal-window__bar');
    focus.mockClear();

    drag(bar, -100, -50);
    bar?.dispatchEvent(pointer('pointermove', 500, 500));
    await fixture.whenStable();

    const moved = { ...before, x: before.x - 100, y: before.y - 50 };
    expect(state(A).rect).toEqual(moved);
    expect(at(0).style.left).toBe(`${String(moved.x)}px`);
    expect(JSON.parse(localStorage.getItem(TERMINAL_WINDOW_KEY) ?? '')).toEqual(moved);
    expect(focus).toHaveBeenCalledOnce();
    expect(sockets).toHaveLength(1);
  });

  it('resizes by an edge', async () => {
    const { at } = await render(A);
    const before = state(A).rect;

    drag(at(0).querySelector('.tf-terminal-window__edge--nw'), -40, -30);

    expect(state(A).rect).toEqual({
      x: before.x - 40,
      y: before.y - 30,
      width: before.width + 40,
      height: before.height + 30,
    });
  });

  it('moves and resizes with the arrow keys', async () => {
    const { at } = await render(A);
    const before = state(A).rect;
    const title = at(0).querySelector('.tf-terminal-window__title');

    title?.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft' }));
    title?.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', shiftKey: true }));

    expect(state(A).rect).toEqual({
      ...before,
      x: before.x - KEYBOARD_STEP_PX,
      height: before.height - KEYBOARD_STEP_PX,
    });
  });

  it('minimizes, maximizes and restores without a new session', async () => {
    const { at, click } = await render(A);
    const before = state(A).rect;

    await click(0, 'minimize');
    expect(at(0).classList).toContain('tf-terminal-window--minimized');
    expect(at(0).querySelector('.tf-terminal-window__edge')).toBeNull();
    focus.mockClear();
    let hiddenOnFocus: boolean | undefined;
    focus.mockImplementation(() => {
      hiddenOnFocus = at(0).classList.contains('tf-terminal-window--minimized');
    });
    await click(0, 'restore');
    expect(hiddenOnFocus).toBe(false);
    await click(0, 'maximize');
    expect([at(0).style.width, at(0).style.height]).toEqual(['1280px', '720px']);
    await click(0, 'restore');

    expect(state(A)).toMatchObject({ mode: 'normal', rect: before });
    expect(sockets).toHaveLength(1);
  });

  it('keeps one window per job and raises the one in use', async () => {
    const { fixture, all, at } = await render(A, B);
    expect(all()).toHaveLength(2);
    expect(state(A).rect).not.toEqual(state(B).rect);
    expect(state(B).order).toBeGreaterThan(state(A).order);

    at(0).dispatchEvent(pointer('pointerdown', 0, 0));
    expect(state(A).order).toBeGreaterThan(state(B).order);

    windows.setMode(B, 'minimized');
    focus.mockClear();
    windows.open(B, B);
    await fixture.whenStable();

    expect(all()).toHaveLength(2);
    expect(state(B)).toMatchObject({ mode: 'normal' });
    expect(state(B).order).toBeGreaterThan(state(A).order);
    expect(focus).toHaveBeenCalledOnce();
    expect(sockets).toHaveLength(2);
  });

  it('offers a new session in a kept sandbox and starts it when opened again', async () => {
    const { fixture, at } = await render(A);
    const reopen = () => at(0).querySelector('.tf-attempt-terminal__reopen');
    sockets[0]?.onclose?.({ reason: 'attempt-finished' });
    TestBed.inject(JobsStore).upsert([jobFixture({ id: A, status: 'failed' })]);
    await fixture.whenStable();
    expect(reopen()).toBeNull();

    const until = new Date(Date.now() + 60_000).toISOString();
    windows.setHeldUntil(A, until);
    await fixture.whenStable();
    expect(reopen()).not.toBeNull();

    windows.open(A, A, null, until);
    await fixture.whenStable();
    expect(sockets).toHaveLength(2);

    sockets[1]?.onclose?.({ reason: 'attempt-finished' });
    windows.setHeldUntil(A, null);
    await fixture.whenStable();
    expect(reopen()).toBeNull();
  });

  it('leaves the other window untouched while one is dragged', async () => {
    const { at } = await render(A, B);
    const other = state(B);

    drag(at(0).querySelector('.tf-terminal-window__bar'), -10, -10);

    expect(state(B)).toBe(other);
  });

  it('closes the session with the window and returns the focus to the button', async () => {
    const opener = document.createElement('button');
    document.body.append(opener);
    const { fixture, all, click } = await render();
    windows.open(A, A, opener);
    await fixture.whenStable();

    await click(0, 'close');

    expect(all()).toEqual([]);
    expect(sockets[0]?.close).toHaveBeenCalledOnce();
    expect(document.activeElement).toBe(opener);
    opener.remove();
  });

  it('takes the full width at the bottom of a narrow page and cannot be dragged there', async () => {
    const { fixture, at } = await render(A);
    const before = state(A).rect;

    window.innerWidth = 400;
    window.dispatchEvent(new Event('resize'));
    await fixture.whenStable();
    drag(at(0).querySelector('.tf-terminal-window__bar'), 50, 50);

    expect([at(0).style.left, at(0).style.width]).toEqual(['0px', '400px']);
    expect(at(0).querySelector('.tf-terminal-window__edge')).toBeNull();
    expect(state(A).rect).toEqual(before);
  });

  it('opens where the last window was left', () => {
    const saved = { x: 10, y: 20, width: 500, height: 300 };
    TestBed.inject(TERMINAL_WINDOW_STORAGE)?.setItem(TERMINAL_WINDOW_KEY, JSON.stringify(saved));

    windows.open(A, A);

    expect(state(A).rect).toEqual(saved);
  });

  it('tells which job got a shell', async () => {
    await render(A);
    const started: string[] = [];
    windows.started$.subscribe((job) => started.push(job));

    sockets[0]?.onmessage?.({ data: new ArrayBuffer(1) });

    expect(started).toEqual([A]);
  });
});
