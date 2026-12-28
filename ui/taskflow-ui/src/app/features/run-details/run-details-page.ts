import { Location } from '@angular/common';
import { Component, computed, inject, input } from '@angular/core';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIcon } from '@angular/material/icon';
import { Router } from '@angular/router';
import { titleFromPage } from '@core/routing/app-title-strategy';
import { shortJobId } from '@entities/job/model/job';
import { JobCard } from '@entities/job/ui/job-card/job-card';
import { JobStatusChip } from '@entities/job/ui/job-status-chip';
import { taskLinks } from '@entities/run/model/run';
import { RunGraph } from '@entities/run/ui/run-graph';
import { RunTaskDeps } from '@entities/run/ui/run-task-deps';
import { type ConfirmDialogData, confirmInDialog } from '@shared/ui/confirm-dialog';
import { ErrorText } from '@shared/ui/error-text';
import { filter } from 'rxjs';
import { RunDetailsStore } from './run-details.store';

@Component({
  selector: 'tf-run-details-page',
  imports: [
    ErrorText,
    JobCard,
    JobStatusChip,
    MatButton,
    MatIcon,
    MatIconButton,
    RunGraph,
    RunTaskDeps,
  ],
  providers: [RunDetailsStore],
  template: `
    <div class="tf-run-details__header">
      <button
        matIconButton
        type="button"
        i18n-aria-label="@@runDetails.back"
        aria-label="Назад к списку"
        (click)="back()"
      >
        <mat-icon svgIcon="tf:arrow_back" />
      </button>
      @if (store.run(); as run) {
        <h1 class="tf-page-title tf-run-details__name" [title]="run.name ?? run.id">
          {{ run.name ?? shortId(run.id) }}
        </h1>
        <tf-job-status-chip [status]="run.status" />
      } @else {
        <h1 class="tf-page-title" i18n="@@runDetails.title">Run</h1>
      }
      <span class="tf-run-details__spacer"></span>
      @if (store.canCancel()) {
        <button matButton type="button" class="tf-run-details__cancel" (click)="askToCancel()">
          <mat-icon svgIcon="tf:cancel" />
          <span i18n="@@runDetails.cancel">Отменить run</span>
        </button>
      } @else if (store.cancelState() === 'requested' && store.run()?.status === 'running') {
        <span class="tf-run-details__note" i18n="@@runDetails.cancelRequested"
          >Отмена запрошена</span
        >
      }
    </div>

    @if (store.cancelError(); as error) {
      <tf-error-text [error]="error" />
    }

    @if (store.error(); as error) {
      <tf-error-text [error]="error" />
    } @else if (store.run(); as run) {
      <div
        class="tf-run-details__body"
        [class.tf-run-details__body--with-panel]="selected() !== null"
      >
        <div class="tf-run-details__graph">
          @if (store.layout(); as layout) {
            <tf-run-graph
              [layout]="layout"
              [names]="store.names()"
              [rules]="store.rules()"
              [statusByJob]="store.statusByJob()"
              [selectedJobId]="selected()"
              (selectJob)="select($event)"
            />
          } @else if (store.layoutError()) {
            <p class="tf-run-details__note" i18n="@@runDetails.layoutFailed">
              Не удалось разложить граф.
            </p>
          } @else {
            <p class="tf-run-details__note" role="status" i18n="@@runDetails.layingOut">
              Раскладываем граф…
            </p>
          }
        </div>
        @if (selected(); as jobId) {
          <aside class="tf-run-details__panel">
            <div class="tf-run-details__panel-header">
              <span class="tf-run-details__panel-title">{{ selectedTitle() }}</span>
              <button
                matIconButton
                type="button"
                i18n-aria-label="@@runDetails.closePanel"
                aria-label="Закрыть панель"
                (click)="select(null)"
              >
                <mat-icon svgIcon="tf:close" />
              </button>
            </div>
            @if (links(); as links) {
              <tf-run-task-deps [links]="links" (selectJob)="select($event)" />
            }
            <tf-job-card [jobId]="jobId" [linkToRun]="false" />
          </aside>
        }
      </div>
    } @else {
      <p class="tf-run-details__note" role="status" i18n="@@runDetails.loading">Загружаем run…</p>
    }
  `,
  styles: `
    .tf-run-details__header {
      display: flex;
      align-items: center;
      gap: 0.5rem;
      margin-bottom: 1rem;
    }

    .tf-run-details__header .tf-page-title {
      margin: 0;
    }

    .tf-run-details__name {
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
    }

    .tf-run-details__spacer {
      flex: 1 1 auto;
    }

    .tf-run-details__note {
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-medium);
    }

    .tf-run-details__body {
      display: grid;
      grid-template-columns: minmax(0, 1fr);
      gap: 1rem;
    }

    .tf-run-details__body--with-panel {
      grid-template-columns: minmax(0, 3fr) minmax(0, 2fr);
    }

    @media (max-width: 959.98px) {
      .tf-run-details__body--with-panel {
        grid-template-columns: minmax(0, 1fr);
      }
    }

    .tf-run-details__graph tf-run-graph {
      height: min(70vh, 48rem);
    }

    .tf-run-details__panel {
      min-width: 0;
    }

    .tf-run-details__panel-header {
      display: flex;
      align-items: center;
      gap: 0.5rem;
    }

    .tf-run-details__panel-title {
      flex: 1 1 auto;
      font: var(--mat-sys-title-medium);
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
    }
  `,
})
export default class RunDetailsPage {
  readonly id = input.required<string>();
  readonly task = input<string | undefined>();

  protected readonly store = inject(RunDetailsStore);
  private readonly router = inject(Router);
  private readonly location = inject(Location);
  private readonly dialog = inject(MatDialog);

  protected readonly selected = computed(() => this.task() ?? null);
  protected readonly links = computed(() => {
    const run = this.store.run();
    const jobId = this.selected();
    return run === null || jobId === null ? null : taskLinks(run, jobId);
  });
  protected readonly selectedTitle = computed(() => {
    const jobId = this.selected();
    return jobId === null ? '' : (this.store.names().get(jobId) ?? '');
  });

  constructor() {
    this.store.show(this.id);
    titleFromPage(() => {
      const run = this.store.run();
      return run === null ? null : (run.name ?? shortJobId(run.id));
    });
  }

  protected readonly shortId = shortJobId;

  protected select(jobId: string | null): void {
    void this.router.navigate([], {
      queryParams: { task: jobId },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  protected askToCancel(): void {
    const data: ConfirmDialogData = {
      title: $localize`:@@runDetails.cancel.title:Отменить run?`,
      message: $localize`:@@runDetails.cancel.message:Запущенные задачи получат SIGTERM, ожидающие не запустятся. Отмену нельзя откатить.`,
      confirm: $localize`:@@runDetails.cancel.confirm:Отменить run`,
    };
    confirmInDialog(this.dialog, data)
      .pipe(filter(Boolean))
      .subscribe(() => {
        this.store.cancel();
      });
  }

  protected back(): void {
    if (this.router.lastSuccessfulNavigation()?.previousNavigation) {
      this.location.back();
    } else {
      void this.router.navigate(['/runs']);
    }
  }
}
