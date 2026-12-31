import { Component, computed, effect, inject, input, untracked } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { type ConfirmDialogData, confirmInDialog } from '@shared/ui/confirm-dialog';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { ErrorText } from '@shared/ui/error-text';
import { filter } from 'rxjs';
import { appliedLimits } from '../../model/job-attempt';
import { TerminalWindows } from '../attempt-terminal/terminal-windows';
import { JobStatusChip } from '../job-status-chip';
import { LogTerminal } from '../log-terminal/log-terminal';
import { JobAttemptRow } from './job-attempt-row';
import { JobCardFields, type JobCardFieldsView, sameFields } from './job-card-fields';
import { JobCardResources } from './job-card-resources';
import { JobCardStore } from './job-card.store';
import { JobPauseNote } from './job-pause-note';
import { askToRetry } from './retry-dialog';
import { toUserError } from '@core/http/api-error';
import { PARAM_ENV_PREFIX } from '@shared/params/param-env';

const SHORT_ID_LENGTH = 8;

let nextId = 0;

@Component({
  selector: 'tf-job-card',
  imports: [
    DateTimePipe,
    ErrorText,
    JobAttemptRow,
    JobCardFields,
    JobCardResources,
    JobPauseNote,
    JobStatusChip,
    LogTerminal,
    MatButton,
    MatIcon,
    RouterLink,
  ],
  providers: [JobCardStore],
  host: { class: 'tf-job-card', '[class.tf-job-card--switching]': 'store.switching()' },
  templateUrl: './job-card.html',
  styleUrl: './job-card.scss',
})
export class JobCard {
  readonly jobId = input.required<string>();
  readonly linkToRun = input(true);

  protected readonly id = `tf-job-card-${String(nextId++)}`;
  protected readonly store = inject(JobCardStore);
  private readonly dialog = inject(MatDialog);
  private readonly terminals = inject(TerminalWindows);

  protected readonly loadError = computed(() => {
    const error = this.store.error();
    return error === null ? null : toUserError(error);
  });
  protected readonly status = computed(() => this.store.job()?.status ?? null);
  protected readonly envPrefix = PARAM_ENV_PREFIX;
  protected readonly triggerId = computed(() => this.store.job()?.triggerId ?? null);
  protected readonly runId = computed(() =>
    this.linkToRun() ? (this.store.job()?.runId ?? null) : null,
  );
  protected readonly tags = computed((): readonly string[] => this.store.job()?.tags ?? [], {
    equal: (a, b) => a.length === b.length && a.every((tag, index) => tag === b[index]),
  });
  protected readonly currentAttempt = computed(() => this.store.job()?.currentAttempt ?? 0);
  protected readonly fields = computed(
    (): JobCardFieldsView | null => {
      const job = this.store.job();
      if (job === undefined) {
        return null;
      }
      const applied = appliedLimits(this.store.attempts());
      return {
        id: job.id,
        command: job.command,
        createdAt: job.createdAt,
        startAt: job.startAt,
        dueAt: job.dueAt,
        finishedAt: job.finishedAt,
        timeoutSeconds: job.timeoutSeconds,
        memoryMiB: job.memoryMiB,
        cpuMillis: job.cpuMillis,
        holdMinutes: job.holdMinutes,
        priority: job.priority,
        appliedMemoryMiB: applied.memoryMiB,
        appliedCpuMillis: applied.cpuMillis,
        retry: job.retry,
        firstStartedAt: this.store.attempts()[0]?.startedAt ?? null,
      };
    },
    { equal: sameFields },
  );
  protected readonly mismatch = computed(() => {
    const attempt = this.store.mismatch();
    return attempt === null ? null : { attempt: attempt.attempt, status: this.status() };
  });

  constructor() {
    this.store.show(this.jobId);
    effect(() => {
      const jobId = this.store.jobId();
      const heldUntil = this.store.heldUntil();
      if (jobId !== null && this.store.isLoaded()) {
        untracked(() => {
          this.terminals.setHeldUntil(jobId, heldUntil);
        });
      }
    });
  }

  protected openTerminal(event: Event): void {
    const job = this.store.job();
    if (job !== undefined) {
      this.terminals.open(
        job.id,
        job.name ?? job.taskKey ?? job.id.slice(0, SHORT_ID_LENGTH),
        event.currentTarget as HTMLElement,
        this.store.heldUntil(),
      );
    }
  }

  protected askToCancel(): void {
    const data: ConfirmDialogData = {
      title: $localize`:@@jobCard.cancel.title:Отменить job?`,
      message: $localize`:@@jobCard.cancel.message:Запущенная команда получит SIGTERM, отложенный job не запустится. Отмену нельзя откатить.`,
      confirm: $localize`:@@jobCard.cancel.confirm:Отменить job`,
    };
    confirmInDialog(this.dialog, data)
      .pipe(filter(Boolean))
      .subscribe(() => {
        this.store.cancel();
      });
  }

  protected askToRetry(): void {
    const job = this.store.job();
    if (job === undefined) {
      return;
    }
    const inRun = job.runId !== null;
    askToRetry(this.dialog, { nextAttempt: job.currentAttempt + 1, inRun })
      .pipe(filter((choice) => choice !== undefined))
      .subscribe((choice) => {
        this.store.retryJob(choice === 'job' ? null : choice);
      });
  }
}
