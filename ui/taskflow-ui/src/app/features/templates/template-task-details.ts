import { Component, computed, input, output } from '@angular/core';
import { MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { LIMIT_DEFAULT_TEXT, coresOf } from '@entities/job/model/job-spec';
import { type JobPriority, PRIORITY_TEXT } from '@entities/job/model/job-priority';
import { TRIGGER_RULE_TEXT } from '@entities/run/ui/run-task-deps';
import type { TemplateTask } from '@entities/template/model/template';
import { NumberPipe } from '@shared/format/number.pipe';
import { PARAM_ENV_PREFIX } from '@shared/params/param-env';

@Component({
  selector: 'tf-template-task-details',
  imports: [MatIcon, MatIconButton, NumberPipe],
  host: { class: 'tf-template-task' },
  template: `
    @let item = task();
    <div class="tf-template-task__head">
      <h2 class="tf-template-task__title">
        <code class="tf-mono">{{ item.key }}</code>
        @if (item.name && item.name !== item.key) {
          <span class="tf-template-task__name">{{ item.name }}</span>
        }
      </h2>
      <button
        matIconButton
        type="button"
        class="tf-template-task__close"
        i18n-aria-label="@@templateTask.close"
        aria-label="Закрыть"
        (click)="closed.emit()"
      >
        <mat-icon svgIcon="tf:close" />
      </button>
    </div>
    @if (item.description; as description) {
      <p class="tf-template-task__muted">{{ description }}</p>
    }
    <pre class="tf-template-task__command tf-mono">{{ item.command }}</pre>
    <dl class="tf-template-task__fields">
      <dt i18n="@@templateTask.timeout">Таймаут</dt>
      <dd i18n="@@templateTask.timeoutValue">{{ item.timeoutSeconds }} с</dd>
      <dt i18n="@@templateTask.priority">Приоритет</dt>
      <dd class="tf-template-task__priority">
        @if (item.priority; as priority) {
          {{ priorityText[priority] }}
        } @else {
          <span i18n="@@templateTask.priorityFromRun"
            >{{ priorityText[runPriority()] }} (как у run-а)</span
          >
        }
      </dd>
      <dt i18n="@@templateTask.memory">Память</dt>
      @if (item.memoryMiB; as memoryMiB) {
        <dd i18n="@@templateTask.memoryValue">{{ memoryMiB | tfNumber }} MiB</dd>
      } @else {
        <dd>{{ limitDefault }}</dd>
      }
      <dt i18n="@@templateTask.cpu">CPU, ядра</dt>
      @if (item.cpuMillis; as cpuMillis) {
        <dd>{{ coresOf(cpuMillis) | tfNumber }}</dd>
      } @else {
        <dd>{{ limitDefault }}</dd>
      }
      @if (item.holdMinutes; as minutes) {
        <dt i18n="@@hold.label">Песочница при ошибке</dt>
        <dd i18n="@@hold.value">хранить {{ minutes | tfNumber }} мин</dd>
      }
      <dt i18n="@@templateTask.retry">Попытки</dt>
      <dd>
        {{ retrySummary() }}
      </dd>
      @if (parents().length > 0) {
        <dt i18n="@@templateTask.parents">Ждёт</dt>
        <dd class="tf-mono">{{ parents().join(', ') }}</dd>
        <dt i18n="@@templateTask.rule">Когда запускать</dt>
        <dd>{{ ruleText() }}</dd>
        <dt i18n="@@templateTask.parentOutputs">Выходы родителей</dt>
        <dd class="tf-mono">{{ parentOutputs() }}</dd>
      }
      @if ((item.tags ?? []).length > 0) {
        <dt i18n="@@templateTask.tags">Теги</dt>
        <dd>{{ (item.tags ?? []).join(', ') }}</dd>
      }
      @if ((item.inputs ?? []).length > 0) {
        <dt i18n="@@templateTask.inputs">Входы</dt>
        <dd class="tf-mono">
          @for (entry of item.inputs ?? []; track $index) {
            <div>{{ entry.resourceId }} → {{ entry.path ?? 'inputs' }}</div>
          }
        </dd>
      }
      @if ((item.outputs ?? []).length > 0) {
        <dt i18n="@@templateTask.outputs">Выходы</dt>
        <dd class="tf-mono">
          @for (entry of item.outputs ?? []; track entry.name) {
            <div>{{ entry.name }}: {{ entry.path }}</div>
          }
        </dd>
      }
      @if (params().length > 0) {
        <dt i18n="@@templateTask.params">Параметры задачи</dt>
        <dd class="tf-mono">
          @for (param of params(); track param.name) {
            <div class="tf-template-task__param">
              {{ envPrefix + param.name }}={{ param.value }}
            </div>
          }
        </dd>
      }
    </dl>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      gap: 0.75rem;
      min-width: 0;
    }

    .tf-template-task__head {
      display: flex;
      align-items: center;
      gap: 0.5rem;
    }

    .tf-template-task__title {
      flex: 1;
      display: flex;
      flex-wrap: wrap;
      align-items: baseline;
      gap: 0.5rem;
      margin: 0;
      font: var(--mat-sys-title-medium);
    }

    .tf-template-task__name,
    .tf-template-task__muted {
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-medium);
    }

    .tf-template-task__muted {
      margin: 0;
    }

    .tf-template-task__command {
      margin: 0;
      padding: 0.5rem 0.75rem;
      overflow: auto;
      max-height: 16rem;
      border-radius: 8px;
      background: var(--mat-sys-surface-container);
      white-space: pre-wrap;
      overflow-wrap: anywhere;
    }

    .tf-template-task__fields {
      display: grid;
      grid-template-columns: max-content minmax(0, 1fr);
      gap: 0.25rem 1rem;
      margin: 0;

      dt {
        color: var(--mat-sys-on-surface-variant);
      }

      dd {
        margin: 0;
        overflow-wrap: anywhere;
      }
    }
  `,
})
export class TemplateTaskDetails {
  readonly task = input.required<TemplateTask>();
  readonly runPriority = input.required<JobPriority>();
  readonly closed = output();

  protected readonly coresOf = coresOf;
  protected readonly priorityText = PRIORITY_TEXT;
  protected readonly limitDefault = LIMIT_DEFAULT_TEXT;
  protected readonly envPrefix = PARAM_ENV_PREFIX;
  protected readonly parents = computed(() => this.task().dependsOn ?? []);
  protected readonly ruleText = computed(
    () => TRIGGER_RULE_TEXT[this.task().triggerRule ?? 'all_success'],
  );
  protected readonly retrySummary = computed(() => {
    const retry = this.task().retry;
    const attempts = retry?.maxAttempts ?? 1;
    return attempts > 1
      ? `${String(attempts)} · ${(retry?.retryOn ?? []).join(', ')} · ${String(retry?.backoffSeconds ?? 0)} s`
      : String(attempts);
  });
  protected readonly parentOutputs = computed(() => {
    const value = this.task().parentOutputs ?? 'all';
    return typeof value === 'string' ? value : value.join(', ');
  });
  protected readonly params = computed(() =>
    Object.entries(this.task().params ?? {})
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([name, value]) => ({ name, value })),
  );
}
