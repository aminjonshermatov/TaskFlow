import {
  Component,
  DOCUMENT,
  DestroyRef,
  type ElementRef,
  InjectionToken,
  ViewEncapsulation,
  afterNextRender,
  computed,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { APP_CONFIG } from '@core/config/app-config';
import { TERMINAL_END_MESSAGES, type TerminalEnd, isProblem, terminalEnd } from './terminal-end';
import { OPEN_TERMINAL_SCREEN, type TerminalScreen, type TerminalSize } from './terminal-screen';

export const TERMINAL_SOCKET = new InjectionToken<(url: string) => WebSocket>('TERMINAL_SOCKET', {
  providedIn: 'root',
  factory: () => (url: string) => new WebSocket(url),
});

export const ACK_EVERY_BYTES = 64 * 1024;

export type TerminalState = 'connecting' | 'open' | 'closed';

let nextId = 0;

@Component({
  selector: 'tf-attempt-terminal',
  imports: [MatButton, MatIcon, MatIconButton],
  encapsulation: ViewEncapsulation.None,
  host: {
    class: 'tf-attempt-terminal',
    role: 'region',
    '[class.tf-attempt-terminal--connecting]': "state() === 'connecting'",
    '[class.tf-attempt-terminal--open]': "state() === 'open'",
    '[class.tf-attempt-terminal--closed]': "state() === 'closed'",
    '[attr.aria-labelledby]': "id + '-title'",
  },
  template: `
    <header class="tf-attempt-terminal__header">
      <h2 class="tf-attempt-terminal__title" [id]="id + '-title'" i18n="@@attemptTerminal.title">
        Терминал
      </h2>
      <span class="tf-attempt-terminal__hint" i18n="@@attemptTerminal.leaveHint"
        >Ctrl+Shift+↑ — выйти из терминала с клавиатуры</span
      >
      <button
        #dismiss
        matIconButton
        type="button"
        class="tf-attempt-terminal__dismiss"
        i18n-aria-label="@@attemptTerminal.dismiss"
        aria-label="Закрыть терминал"
        (click)="dismissed.emit()"
      >
        <mat-icon svgIcon="tf:close" />
      </button>
    </header>
    <div class="tf-attempt-terminal__frame">
      <div #screen class="tf-attempt-terminal__screen"></div>
    </div>
    <footer class="tf-attempt-terminal__footer">
      <span class="tf-attempt-terminal__status" role="status">
        @switch (state()) {
          @case ('connecting') {
            <span i18n="@@attemptTerminal.connecting">Подключаемся к воркеру…</span>
          }
          @case ('open') {
            <span i18n="@@attemptTerminal.open"
              >Shell работает в песочнице попытки и закроется вместе с ней.</span
            >
          }
          @case ('closed') {
            <span
              class="tf-attempt-terminal__end"
              [class.tf-attempt-terminal__end--problem]="problem()"
              >{{ endMessage() }}</span
            >
          }
        }
      </span>
      @if (state() === 'closed' && available()) {
        <button
          matButton="tonal"
          type="button"
          class="tf-attempt-terminal__reopen"
          (click)="reopen()"
          i18n="@@attemptTerminal.reopen"
        >
          Открыть заново
        </button>
      }
    </footer>
  `,
  styleUrls: ['./attempt-terminal.scss', './xterm.scss'],
})
export class AttemptTerminal {
  readonly jobId = input.required<string>();
  readonly available = input(false);
  readonly started = output();
  readonly dismissed = output();

  protected readonly id = `tf-attempt-terminal-${String(nextId++)}`;
  protected readonly state = signal<TerminalState>('connecting');
  private readonly end = signal<TerminalEnd | null>(null);
  protected readonly endMessage = computed(() => {
    const end = this.end();
    return end === null ? '' : TERMINAL_END_MESSAGES[end];
  });
  protected readonly problem = computed(() => {
    const end = this.end();
    return end !== null && isProblem(end);
  });

  private readonly host = viewChild.required<ElementRef<HTMLElement>>('screen');
  private readonly dismissButton = viewChild.required('dismiss', { read: MatIconButton });
  private readonly openScreen = inject(OPEN_TERMINAL_SCREEN);
  private readonly createSocket = inject(TERMINAL_SOCKET);
  private readonly apiBaseUrl = inject(APP_CONFIG).apiBaseUrl;
  private readonly document = inject(DOCUMENT);
  private screen: TerminalScreen | null = null;
  private socket: WebSocket | null = null;

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      void this.start(destroyRef);
    });
    destroyRef.onDestroy(() => {
      this.disconnect();
      this.screen?.dispose();
    });
  }

  protected reopen(): void {
    const screen = this.screen;
    if (screen !== null) {
      screen.reset();
      this.connect(screen);
    }
  }

  private async start(destroyRef: DestroyRef): Promise<void> {
    const screen = await this.openScreen(this.host().nativeElement, {
      input: (data) => {
        this.send(data);
      },
      resize: (size) => {
        this.sendSize(size);
      },
      leave: () => {
        this.dismissButton().focus();
      },
    });
    if (destroyRef.destroyed) {
      screen.dispose();
      return;
    }
    this.screen = screen;
    this.host().nativeElement.scrollIntoView({ block: 'nearest' });
    this.connect(screen);
  }

  private connect(screen: TerminalScreen): void {
    this.disconnect();
    this.end.set(null);
    this.state.set('connecting');
    screen.setActive(true);
    screen.focus();

    const asked = screen.size;
    const socket = this.createSocket(this.url(asked));
    socket.binaryType = 'arraybuffer';
    this.socket = socket;
    let accepted = false;
    let shown = 0;
    let acknowledged = 0;
    socket.onopen = () => {
      accepted = true;
      const { columns, rows } = screen.size;
      if (columns !== asked.columns || rows !== asked.rows) {
        this.sendSize({ columns, rows });
      }
    };
    socket.onmessage = (event: MessageEvent<ArrayBuffer>) => {
      if (this.state() !== 'open') {
        this.state.set('open');
        this.started.emit();
      }
      const data = new Uint8Array(event.data);
      screen.write(data, () => {
        shown += data.length;
        if (this.socket === socket && shown - acknowledged >= ACK_EVERY_BYTES) {
          acknowledged = shown;
          this.send(JSON.stringify({ type: 'ack', offset: shown }));
        }
      });
    };
    socket.onclose = (event) => {
      this.socket = null;
      screen.setActive(false);
      this.end.set(terminalEnd(accepted, event.reason));
      this.state.set('closed');
    };
  }

  private disconnect(): void {
    const socket = this.socket;
    if (socket === null) {
      return;
    }
    this.socket = null;
    socket.onopen = null;
    socket.onmessage = null;
    socket.onclose = null;
    socket.close();
  }

  private send(data: string | Uint8Array<ArrayBuffer>): void {
    if (this.socket?.readyState === WebSocket.OPEN) {
      this.socket.send(data);
    }
  }

  private sendSize({ columns, rows }: TerminalSize): void {
    this.send(JSON.stringify({ type: 'resize', columns, rows }));
  }

  private url({ columns, rows }: TerminalSize): string {
    const url = new URL(
      `${this.apiBaseUrl}/api/jobs/${this.jobId()}/terminal`,
      this.document.baseURI,
    );
    url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
    url.searchParams.set('columns', String(columns));
    url.searchParams.set('rows', String(rows));
    return url.href;
  }
}
