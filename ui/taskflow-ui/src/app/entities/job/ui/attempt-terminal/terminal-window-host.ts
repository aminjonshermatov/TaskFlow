import { Component, computed, inject } from '@angular/core';
import { TerminalWindow } from './terminal-window';
import { TerminalWindows } from './terminal-windows';

@Component({
  selector: 'tf-terminal-window-host',
  imports: [TerminalWindow],
  template: `
    @for (window of windows.all(); track window.jobId) {
      <tf-terminal-window [window]="window" [trayIndex]="tray().indexOf(window.jobId)" />
    }
  `,
  styles: `
    :host {
      position: fixed;
      z-index: 950;
      inset: 0;
      pointer-events: none;
    }
  `,
})
export class TerminalWindowHost {
  protected readonly windows = inject(TerminalWindows);
  protected readonly tray = computed(() =>
    this.windows
      .all()
      .filter((window) => window.mode === 'minimized')
      .map((window) => window.jobId),
  );
}
