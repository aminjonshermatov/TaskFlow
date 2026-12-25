import { Clipboard } from '@angular/cdk/clipboard';
import { Component, inject, input, signal } from '@angular/core';
import { MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { MatTooltip } from '@angular/material/tooltip';
import { toUserError } from '@core/http/api-error';
import { createTarGz, createZip } from '@shared/archive/archive';
import { SAVE_FILE } from '@shared/browser/save-file';
import { NumberPipe } from '@shared/format/number.pipe';
import { ErrorText, type UserError } from '@shared/ui/error-text';
import { shortJobId } from '../../model/job';
import { byAttempt, formatLog } from '../../model/log-export';
import { LogStore } from './log.store';

export type DownloadFormat = 'log' | 'zip' | 'tar';

export type ExportResult =
  | { readonly kind: 'copied' | 'saved'; readonly lines: number }
  | { readonly kind: 'failed'; readonly error: UserError };

interface DownloadOption {
  readonly format: DownloadFormat;
  readonly label: string;
  readonly title: string;
}

const DOWNLOADS: readonly DownloadOption[] = [
  {
    format: 'log',
    label: '.log',
    title: $localize`:@@logTerminal.downloadLog:Логи выбранной попытки одним файлом .log`,
  },
  {
    format: 'zip',
    label: '.zip',
    title: $localize`:@@logTerminal.downloadZip:Все попытки, архив .zip: файл на попытку`,
  },
  {
    format: 'tar',
    label: '.tar.gz',
    title: $localize`:@@logTerminal.downloadTar:Все попытки, архив .tar.gz: файл на попытку`,
  },
];

// Copy and download read the whole archive of the job, not the terminal window (spec §8.6). Their state
// lives here, so a click or a status change re-renders this toolbar part and not the log rows.
@Component({
  selector: 'tf-log-export',
  imports: [ErrorText, MatIcon, MatIconButton, MatTooltip, NumberPipe],
  host: { class: 'tf-log-export' },
  template: `
    <span class="tf-log-export__status" role="status">
      @if (exporting()) {
        <span i18n="@@logTerminal.exporting">Собираем логи…</span>
      } @else if (status(); as status) {
        @switch (status.kind) {
          @case ('copied') {
            <span i18n="@@logTerminal.copied"
              >Скопировано:
              {status.lines, plural,
                one {{{ status.lines | tfNumber }} строка}
                few {{{ status.lines | tfNumber }} строки}
                many {{{ status.lines | tfNumber }} строк}
                other {{{ status.lines | tfNumber }} строки}
              }</span
            >
          }
          @case ('saved') {
            <span i18n="@@logTerminal.saved"
              >Скачано:
              {status.lines, plural,
                one {{{ status.lines | tfNumber }} строка}
                few {{{ status.lines | tfNumber }} строки}
                many {{{ status.lines | tfNumber }} строк}
                other {{{ status.lines | tfNumber }} строки}
              }</span
            >
          }
          @case ('failed') {
            <span class="tf-log-export__problem"
              ><span i18n="@@logTerminal.exportFailed">Не удалось собрать логи.</span>
              <tf-error-text [error]="status.error"
            /></span>
          }
        }
      }
    </span>
    <button
      matIconButton
      type="button"
      class="tf-log-export__copy"
      [disabled]="exporting() || attempt() === null"
      (click)="copy()"
      i18n-aria-label="@@logTerminal.copy"
      aria-label="Копировать логи попытки"
      i18n-matTooltip="@@logTerminal.copyTooltip"
      matTooltip="Копировать логи попытки"
    >
      <mat-icon svgIcon="tf:content_copy" />
    </button>
    <div
      class="tf-log-export__download"
      role="group"
      i18n-aria-label="@@logTerminal.download"
      aria-label="Скачать логи"
    >
      <mat-icon svgIcon="tf:download" aria-hidden="true" />
      @for (option of downloads; track option.format) {
        <button
          type="button"
          class="tf-log-export__option"
          [disabled]="exporting() || attempt() === null"
          [title]="option.title"
          (click)="download(option.format)"
        >
          {{ option.label }}
        </button>
      }
    </div>
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      gap: 0.5rem;
    }

    .tf-log-export__status {
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-small);
    }

    .tf-log-export__problem {
      color: var(--mat-sys-error);
    }

    .tf-log-export__copy {
      --mat-icon-button-state-layer-size: 2.25rem;

      padding: 0.375rem;
    }

    .tf-log-export__download {
      display: flex;
      align-items: center;
      gap: 0.125rem;
      color: var(--mat-sys-on-surface-variant);
    }

    .tf-log-export__download mat-icon {
      margin-inline-end: 0.25rem;
    }

    .tf-log-export__option {
      padding: 0.25rem 0.5rem;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: var(--mat-sys-corner-extra-small);
      background: none;
      color: var(--mat-sys-primary);
      font: var(--mat-sys-label-large);
      cursor: pointer;
    }

    .tf-log-export__option:hover:not(:disabled) {
      background: color-mix(in srgb, var(--mat-sys-primary) 8%, transparent);
    }

    .tf-log-export__option:focus-visible {
      outline: 2px solid var(--mat-sys-primary);
      outline-offset: 1px;
    }

    .tf-log-export__option:disabled {
      color: var(--mat-sys-on-surface-variant);
      cursor: default;
    }
  `,
})
export class LogExport {
  readonly jobId = input.required<string>();
  readonly attempt = input<number | null>(null);
  readonly withTime = input(true);

  private readonly store = inject(LogStore);
  private readonly clipboard = inject(Clipboard);
  private readonly saveFile = inject(SAVE_FILE);

  protected readonly downloads = DOWNLOADS;
  protected readonly exporting = signal(false);
  protected readonly status = signal<ExportResult | null>(null);

  async copy(): Promise<void> {
    const attempt = this.attempt();
    if (attempt === null) {
      return;
    }
    await this.run(async () => {
      const lines = await this.store.exportLines(attempt);
      if (!this.clipboard.copy(formatLog(lines, this.withTime()))) {
        throw new Error('Clipboard is not available.');
      }
      return { kind: 'copied', lines: lines.length };
    });
  }

  async download(format: DownloadFormat): Promise<void> {
    const attempt = this.attempt();
    if (attempt === null) {
      return;
    }
    const prefix = `job-${shortJobId(this.jobId())}`;
    const withTime = this.withTime();
    await this.run(async () => {
      if (format === 'log') {
        const lines = await this.store.exportLines(attempt);
        this.saveFile(
          new Blob([formatLog(lines, withTime)], { type: 'text/plain;charset=utf-8' }),
          `${prefix}-attempt-${String(attempt)}.log`,
        );
        return { kind: 'saved', lines: lines.length };
      }
      const lines = await this.store.exportLines();
      const encoder = new TextEncoder();
      const files = [...byAttempt(lines)].map(([number, own]) => ({
        name: `attempt-${String(number)}.log`,
        data: encoder.encode(formatLog(own, withTime)),
      }));
      const archive = format === 'zip' ? await createZip(files) : await createTarGz(files);
      this.saveFile(archive, `${prefix}-logs.${format === 'zip' ? 'zip' : 'tar.gz'}`);
      return { kind: 'saved', lines: lines.length };
    });
  }

  private async run(job: () => Promise<ExportResult>): Promise<void> {
    if (this.exporting()) {
      return;
    }
    this.exporting.set(true);
    this.status.set(null);
    try {
      this.status.set(await job());
    } catch (error) {
      this.status.set({ kind: 'failed', error: toUserError(error) });
    } finally {
      this.exporting.set(false);
    }
  }
}
