import { DOCUMENT } from '@angular/common';
import {
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  numberAttribute,
  signal,
} from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { Router, RouterLink } from '@angular/router';
import { JobPriorityBadge } from '@entities/job/ui/job-priority-badge';
import { JobStatusChip } from '@entities/job/ui/job-status-chip';
import { RunGraph } from '@entities/run/ui/run-graph';
import { RunTaskBar } from '@entities/run/ui/run-task-bar';
import {
  PARAM_ENV_PREFIX,
  type TemplateVersionSummary,
  overriddenIn,
} from '@entities/template/model/template';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { type ConfirmDialogData, confirmInDialog } from '@shared/ui/confirm-dialog';
import { ErrorText } from '@shared/ui/error-text';
import { filter } from 'rxjs';
import { openRunTemplate } from './run-template-dialog';
import { TemplateTaskDetails } from './template-task-details';
import { TemplateStore } from './template.store';

const NO_STATUSES = new Map<string, never>();
const EXPANDED_CLASS = 'tf-run-expanded';

@Component({
  selector: 'tf-template-page',
  imports: [
    DateTimePipe,
    ErrorText,
    JobPriorityBadge,
    JobStatusChip,
    MatButton,
    RouterLink,
    RunGraph,
    RunTaskBar,
    TemplateTaskDetails,
    TimeTitlePipe,
  ],
  providers: [TemplateStore],
  host: {
    '(document:fullscreenchange)': 'syncFullscreen()',
    '(document:keydown.escape)': 'escape($event)',
  },
  templateUrl: './template-page.html',
  styleUrl: './template-page.scss',
})
export default class TemplatePage {
  readonly id = input.required<string>();
  readonly version = input<number | undefined, unknown>(undefined, {
    transform: (value: unknown) =>
      value === undefined || value === null || value === '' ? undefined : numberAttribute(value),
  });

  protected readonly store = inject(TemplateStore);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  protected readonly envPrefix = PARAM_ENV_PREFIX;
  protected readonly noStatuses = NO_STATUSES;
  protected readonly ids = { params: 'tf-template-params', runs: 'tf-template-runs' } as const;
  protected readonly archived = computed(
    () => (this.store.template()?.archivedAt ?? null) !== null,
  );
  protected readonly isLatest = computed(
    () => this.store.version()?.version === this.store.template()?.latestVersion,
  );

  private readonly document = inject(DOCUMENT);
  protected readonly expanded = signal(false);
  protected readonly selectedKey = signal<string | null>(null);
  protected readonly selectedTask = computed(() => {
    const key = this.selectedKey();
    return key === null
      ? null
      : (this.store.version()?.definition.tasks.find((task) => task.key === key) ?? null);
  });

  constructor() {
    effect(() => {
      this.document.documentElement.classList.toggle(EXPANDED_CLASS, this.expanded());
    });
    inject(DestroyRef).onDestroy(() => {
      this.leaveExpanded();
      this.document.documentElement.classList.remove(EXPANDED_CLASS);
    });
    this.store.show(
      computed(() => ({ id: this.id(), version: this.version() ?? null }), {
        equal: (a, b) => a.id === b.id && a.version === b.version,
      }),
    );
  }

  protected selectKey(key: string): void {
    this.selectedKey.set(this.selectedKey() === key ? null : key);
  }

  protected toggleFullscreen(): void {
    if (this.expanded()) {
      this.leaveExpanded();
      return;
    }
    this.expanded.set(true);
    this.document.documentElement.requestFullscreen().catch(() => undefined);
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

  private leaveExpanded(): void {
    if (!this.expanded()) {
      return;
    }
    this.expanded.set(false);
    if (this.document.fullscreenElement !== null) {
      this.document.exitFullscreen().catch(() => undefined);
    }
  }

  protected overridden(name: string): readonly string[] {
    return overriddenIn(this.store.version()?.definition.tasks ?? [], name);
  }

  protected versionLabel(version: TemplateVersionSummary): string {
    const label = $localize`:@@template.versionOption:версия ${version.version}:number:`;
    return version.note === null ? label : `${label} — ${version.note}`;
  }

  protected selectVersion(event: Event): void {
    const version = Number((event.target as HTMLSelectElement).value);
    void this.router.navigate([], {
      queryParams: { version: version === this.store.template()?.latestVersion ? null : version },
      queryParamsHandling: 'merge',
    });
  }

  protected launch(): void {
    const template = this.store.template();
    const version = this.store.version();
    if (template === null || version === null) {
      return;
    }
    openRunTemplate(this.dialog, { templateId: template.id, templateName: template.name, version })
      .pipe(filter((runId): runId is string => runId !== undefined))
      .subscribe((runId) => {
        void this.router.navigate(['/runs', runId]);
      });
  }

  protected archive(): void {
    const data: ConfirmDialogData = {
      title: $localize`:@@template.archive.title:Убрать шаблон в архив?`,
      message: $localize`:@@template.archive.message:Его нельзя будет запускать и менять, но страница и версии останутся доступны по ссылкам из run-ов. Шаблон можно восстановить, а его имя освободится для нового.`,
      confirm: $localize`:@@template.archive.confirm:В архив`,
    };
    confirmInDialog(this.dialog, data)
      .pipe(filter(Boolean))
      .subscribe(() => {
        this.store.archive();
      });
  }
}
