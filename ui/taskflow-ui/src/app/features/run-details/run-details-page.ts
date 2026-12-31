import { DOCUMENT, Location } from '@angular/common';
import { Component, DestroyRef, computed, effect, inject, input, signal } from '@angular/core';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIcon } from '@angular/material/icon';
import { Router, RouterLink } from '@angular/router';
import { titleFromPage } from '@core/routing/app-title-strategy';
import { shortJobId } from '@entities/job/model/job';
import { JobCard } from '@entities/job/ui/job-card/job-card';
import { jobParamViews, sameParams } from '@entities/job/ui/job-card/job-card.store';
import { JobPriorityBadge } from '@entities/job/ui/job-priority-badge';
import { JobStatusChip } from '@entities/job/ui/job-status-chip';
import { taskLinks } from '@entities/run/model/run';
import { RunGraph } from '@entities/run/ui/run-graph';
import { RunTaskDeps } from '@entities/run/ui/run-task-deps';
import { type ConfirmDialogData, confirmInDialog } from '@shared/ui/confirm-dialog';
import { ErrorText } from '@shared/ui/error-text';
import { filter } from 'rxjs';
import { RunDetailsStore } from './run-details.store';

const EXPANDED_CLASS = 'tf-run-expanded';

@Component({
  selector: 'tf-run-details-page',
  imports: [
    ErrorText,
    JobCard,
    JobPriorityBadge,
    JobStatusChip,
    MatButton,
    MatIcon,
    MatIconButton,
    RouterLink,
    RunGraph,
    RunTaskDeps,
  ],
  providers: [RunDetailsStore],
  host: {
    '(document:fullscreenchange)': 'syncFullscreen()',
    '(document:keydown.escape)': 'escape($event)',
  },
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
        <tf-job-priority-badge [priority]="run.priority" />
        @if (run.templateId; as templateId) {
          <a
            class="tf-run-details__template"
            [routerLink]="['/templates', templateId]"
            [queryParams]="{ version: run.templateVersion }"
            i18n="@@runDetails.openTemplate"
            >Шаблон v{{ run.templateVersion }}</a
          >
        }
        @if (run.triggerId; as triggerId) {
          <a
            class="tf-run-details__trigger"
            [routerLink]="['/schedules', triggerId]"
            i18n="@@runDetails.openTrigger"
            >Расписание</a
          >
        }
      } @else {
        <h1 class="tf-page-title" i18n="@@runDetails.title">Run</h1>
      }
      @if (params().length > 0) {
        <span
          class="tf-run-details__params"
          i18n-title="@@runDetails.params"
          title="Параметры шаблона"
        >
          @for (param of params(); track param.name) {
            <code class="tf-mono tf-run-details__param">{{ param.name }}={{ param.value }}</code>
          }
        </span>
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
        [class.tf-run-details__body--expanded]="expanded()"
      >
        <div class="tf-run-details__graph">
          @if (store.layout(); as layout) {
            <tf-run-graph
              [layout]="layout"
              [names]="store.names()"
              [rules]="store.rules()"
              [statusByJob]="store.statusByJob()"
              [selectedJobId]="selected()"
              [fullscreen]="expanded()"
              (selectJob)="select($event)"
              (toggleFullscreen)="toggleFullscreen()"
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

    .tf-run-details__params {
      display: flex;
      flex-wrap: wrap;
      gap: 0.25rem;
    }

    .tf-run-details__param {
      padding: 0 0.375rem;
      border-radius: 4px;
      background: var(--mat-sys-surface-container-high);
      font-size: 0.8125rem;
    }

    .tf-run-details__template,
    .tf-run-details__trigger {
      color: var(--mat-sys-tertiary);
      font: var(--mat-sys-label-large);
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

    .tf-run-details__body--expanded {
      position: fixed;
      inset: 0;
      z-index: 900;
      padding: 1rem;
      background: var(--mat-sys-surface);
      animation: tf-run-details-expand 160ms ease-out;
    }

    @keyframes tf-run-details-expand {
      from {
        opacity: 0;
        transform: scale(0.98);
      }
    }

    @media (prefers-reduced-motion: reduce) {
      .tf-run-details__body--expanded {
        animation: none;
      }
    }

    .tf-run-details__body--expanded .tf-run-details__graph tf-run-graph {
      height: calc(100dvh - 2rem);
    }

    .tf-run-details__body--expanded .tf-run-details__panel {
      max-height: calc(100dvh - 2rem);
      overflow: auto;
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
  private readonly document = inject(DOCUMENT);

  protected readonly expanded = signal(false);
  protected readonly params = computed(() => jobParamViews(this.store.run()?.params), {
    equal: sameParams,
  });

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
    effect(() => {
      this.document.documentElement.classList.toggle(EXPANDED_CLASS, this.expanded());
    });
    inject(DestroyRef).onDestroy(() => {
      this.leaveExpanded();
      this.document.documentElement.classList.remove(EXPANDED_CLASS);
    });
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

  protected toggleFullscreen(): void {
    if (this.expanded()) {
      this.leaveExpanded();
      return;
    }
    this.expanded.set(true);
    this.document.documentElement.requestFullscreen().catch(() => undefined);
  }

  protected leaveExpanded(): void {
    if (!this.expanded()) {
      return;
    }
    this.expanded.set(false);
    if (this.document.fullscreenElement !== null) {
      this.document.exitFullscreen().catch(() => undefined);
    }
  }

  protected escape(event: Event): void {
    if (
      event.target instanceof Element &&
      event.target.closest('.cdk-overlay-container') !== null
    ) {
      return;
    }
    this.leaveExpanded();
  }

  protected syncFullscreen(): void {
    if (this.document.fullscreenElement === null) {
      this.expanded.set(false);
    }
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
