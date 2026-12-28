import { Component, computed, input, output } from '@angular/core';
import { JobStatusChip } from '@entities/job/ui/job-status-chip';
import { type TaskLinks, type TriggerRule, taskReason } from '../model/run';

export const TRIGGER_RULE_TEXT: Readonly<Record<TriggerRule, string>> = {
  all_success: $localize`:@@runTask.rule.allSuccess:все родители завершились успешно`,
  all_done: $localize`:@@runTask.rule.allDone:все родители завершились, с любым исходом`,
  any_success: $localize`:@@runTask.rule.anySuccess:хотя бы один родитель завершился успешно`,
  any_done: $localize`:@@runTask.rule.anyDone:завершился хотя бы один родитель, с любым исходом`,
};

export const TRIGGER_RULE_SHORT: Readonly<Record<TriggerRule, string>> = {
  all_success: $localize`:@@runTask.ruleShort.allSuccess:все успешны`,
  all_done: $localize`:@@runTask.ruleShort.allDone:все завершены`,
  any_success: $localize`:@@runTask.ruleShort.anySuccess:первый успех`,
  any_done: $localize`:@@runTask.ruleShort.anyDone:первый финиш`,
};

@Component({
  selector: 'tf-run-task-deps',
  imports: [JobStatusChip],
  host: { class: 'tf-run-task-deps' },
  template: `
    @let reason = this.reason();
    <p class="tf-run-task-deps__rule">
      @if (reason.kind === 'root') {
        <span i18n="@@runTask.root"
          >Родителей нет: задача запускается сразу при создании run-а.</span
        >
      } @else {
        <span class="tf-run-task-deps__label" i18n="@@runTask.ruleLabel">Условие:</span>
        <span class="tf-run-task-deps__rule-name" [title]="ruleText()">{{ ruleShort() }}</span>
        <code class="tf-run-task-deps__rule-id tf-mono">{{ links().task.triggerRule }}</code>
      }
    </p>
    @switch (reason.kind) {
      @case ('waiting') {
        <p class="tf-run-task-deps__why tf-run-task-deps__why--waiting" i18n="@@runTask.waiting">
          Ещё не запускалась: ждёт, пока завершатся родители, отмеченные ниже.
        </p>
      }
      @case ('skipped') {
        <p class="tf-run-task-deps__why tf-run-task-deps__why--skipped" role="note">
          @switch (links().task.triggerRule) {
            @case ('all_success') {
              <span i18n="@@runTask.skipped.allSuccess"
                >Пропущена и уже не запустится: для запуска нужен успех всех родителей, а отмеченные
                ниже завершились неуспешно.</span
              >
            }
            @case ('any_success') {
              <span i18n="@@runTask.skipped.anySuccess"
                >Пропущена и уже не запустится: ни один родитель не завершился успешно.</span
              >
            }
            @default {
              <span i18n="@@runTask.skipped.other"
                >Пропущена и уже не запустится: условие запуска стало невыполнимым.</span
              >
            }
          }
        </p>
      }
    }
    @if (links().parents.length > 0) {
      <h3 class="tf-run-task-deps__title" i18n="@@runTask.parents">Зависит от</h3>
      <ul class="tf-run-task-deps__list">
        @for (parent of links().parents; track parent.jobId) {
          <li>
            <button
              type="button"
              [attr.class]="taskClass(parent.jobId)"
              (click)="selectJob.emit(parent.jobId)"
            >
              <span class="tf-run-task-deps__name">{{ parent.name ?? parent.key }}</span>
              <tf-job-status-chip [status]="parent.status" />
            </button>
          </li>
        }
      </ul>
    }
    @if (links().children.length > 0) {
      <h3 class="tf-run-task-deps__title" i18n="@@runTask.children">От неё зависят</h3>
      <ul class="tf-run-task-deps__list">
        @for (child of links().children; track child.jobId) {
          <li>
            <button
              type="button"
              class="tf-run-task-deps__task"
              (click)="selectJob.emit(child.jobId)"
            >
              <span class="tf-run-task-deps__name">{{ child.name ?? child.key }}</span>
              <tf-job-status-chip [status]="child.status" />
            </button>
          </li>
        }
      </ul>
    }
  `,
  styles: `
    :host {
      display: block;
      margin-bottom: 1rem;
      padding-bottom: 1rem;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
    }

    .tf-run-task-deps__rule {
      margin: 0 0 0.5rem;
      font: var(--mat-sys-body-medium);
    }

    .tf-run-task-deps__label {
      margin-inline-end: 0.25rem;
      color: var(--mat-sys-on-surface-variant);
    }

    .tf-run-task-deps__rule-name {
      font-weight: 500;
      cursor: help;
    }

    .tf-run-task-deps__rule-id {
      margin-left: 0.25rem;
      padding: 0 0.375rem;
      border-radius: 4px;
      background: var(--mat-sys-surface-container);
      color: var(--mat-sys-on-surface-variant);
      font-size: 0.85em;
    }

    .tf-run-task-deps__why {
      margin: 0 0 0.75rem;
      padding: 0.5rem 0.75rem;
      border-radius: 8px;
      font: var(--mat-sys-body-medium);
    }

    .tf-run-task-deps__why--waiting {
      background: var(--mat-sys-surface-container);
    }

    .tf-run-task-deps__why--skipped {
      background: color-mix(in srgb, var(--tf-status-upstream-failed) 14%, transparent);
    }

    .tf-run-task-deps__title {
      margin: 0.5rem 0 0.25rem;
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-label-large);
    }

    .tf-run-task-deps__list {
      display: flex;
      flex-wrap: wrap;
      gap: 0.5rem;
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .tf-run-task-deps__task {
      display: inline-flex;
      align-items: center;
      gap: 0.5rem;
      padding: 0.25rem 0.25rem 0.25rem 0.75rem;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: 999px;
      background: transparent;
      color: var(--mat-sys-on-surface);
      font: var(--mat-sys-label-large);
      cursor: pointer;
    }

    .tf-run-task-deps__task--marked {
      border-color: var(--mat-sys-primary);
      border-width: 2px;
    }
  `,
})
export class RunTaskDeps {
  readonly links = input.required<TaskLinks>();
  readonly selectJob = output<string>();

  protected readonly reason = computed(() => taskReason(this.links()));
  protected readonly ruleText = computed(() => TRIGGER_RULE_TEXT[this.links().task.triggerRule]);
  protected readonly ruleShort = computed(() => TRIGGER_RULE_SHORT[this.links().task.triggerRule]);

  private readonly marked = computed(() => {
    const reason = this.reason();
    const tasks =
      reason.kind === 'waiting' ? reason.on : reason.kind === 'skipped' ? reason.because : [];
    return new Set(tasks.map((task) => task.jobId));
  });

  protected taskClass(jobId: string): string {
    return this.marked().has(jobId)
      ? 'tf-run-task-deps__task tf-run-task-deps__task--marked'
      : 'tf-run-task-deps__task';
  }
}
