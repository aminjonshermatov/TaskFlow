import { Component, computed, inject, input } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { Router, RouterLink } from '@angular/router';
import { shortJobId } from '@entities/job/model/job';
import { JobPriorityBadge } from '@entities/job/ui/job-priority-badge';
import { fireOutcome } from '@entities/trigger/model/trigger';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { NumberPipe } from '@shared/format/number.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { type ConfirmDialogData, confirmInDialog } from '@shared/ui/confirm-dialog';
import { ErrorText } from '@shared/ui/error-text';
import { filter } from 'rxjs';
import { ScheduleStore } from './schedule.store';

@Component({
  selector: 'tf-schedule-page',
  imports: [
    DateTimePipe,
    ErrorText,
    JobPriorityBadge,
    MatButton,
    NumberPipe,
    RouterLink,
    TimeTitlePipe,
  ],
  providers: [ScheduleStore],
  templateUrl: './schedule-page.html',
  styleUrl: './schedule-page.scss',
})
export default class SchedulePage {
  readonly id = input.required<string>();

  protected readonly store = inject(ScheduleStore);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  protected readonly shortId = shortJobId;
  protected readonly ids = { history: 'tf-schedule-history' } as const;

  protected readonly fires = computed(() =>
    this.store.fires().map((fire) => ({ ...fire, outcome: fireOutcome(fire) })),
  );
  protected readonly priority = computed(() => {
    const trigger = this.store.trigger();
    return (trigger?.template ?? trigger?.run ?? trigger?.job)?.priority ?? 'normal';
  });
  protected readonly launches = computed(() => {
    const trigger = this.store.trigger();
    if (trigger === null) {
      return null;
    }
    if (trigger.kind === 'template' && trigger.template != null) {
      return {
        kind: 'template' as const,
        templateId: trigger.template.templateId,
        version: trigger.template.version ?? null,
      };
    }
    return trigger.kind === 'run'
      ? {
          kind: 'run' as const,
          name: trigger.run?.name ?? null,
          tasks: trigger.run?.tasks.length ?? 0,
        }
      : {
          kind: 'job' as const,
          name: trigger.job?.name ?? null,
          command: trigger.job?.command ?? '',
        };
  });

  constructor() {
    this.store.show(this.id);
  }

  protected remove(): void {
    const data: ConfirmDialogData = {
      title: $localize`:@@schedule.delete.title:Удалить расписание?`,
      message: $localize`:@@schedule.delete.message:Новых запусков не будет. Созданные им job-ы и run-ы останутся, история срабатываний удалится.`,
      confirm: $localize`:@@schedule.delete.confirm:Удалить`,
    };
    confirmInDialog(this.dialog, data)
      .pipe(filter(Boolean))
      .subscribe(() => {
        this.store.remove(() => void this.router.navigate(['/schedules']));
      });
  }
}
