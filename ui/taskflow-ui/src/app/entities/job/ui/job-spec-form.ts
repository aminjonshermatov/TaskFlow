import { Component, computed, inject, input, output } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { type FieldTree, FormField } from '@angular/forms/signals';
import { Clock } from '@core/time/clock';
import { FieldErrors } from '@shared/forms/field-errors';
import { CodeEditor } from '@shared/ui/code-editor/code-editor';
import { type JobSpecDraft, LIMIT_DEFAULT_TEXT, RETRY_REASONS } from '../model/job-spec';
import { type JobPriority, PRIORITY_TEXT } from '../model/job-priority';
import { type LimitBounds, formatRange } from '../model/worker-limits';
import { WorkerLimitsSource } from '../data/worker-limits-source';
import { FORMAT_NUMBER } from '@shared/format/number';
import { NumberPipe } from '@shared/format/number.pipe';
import { JobLimitNote } from './job-limit-note';
import { JobResourcesFields } from './job-resources-fields';
import { JobParamsFields } from './job-params-fields';
import { JobPrioritySelect } from './job-priority-select';
import { JobTagInput } from './job-tag-input';

let nextId = 0;

@Component({
  selector: 'tf-job-spec-form',
  imports: [
    CodeEditor,
    FieldErrors,
    FormField,
    JobLimitNote,
    JobParamsFields,
    JobPrioritySelect,
    JobResourcesFields,
    JobTagInput,
    NumberPipe,
  ],
  host: { class: 'tf-job-spec-form' },
  templateUrl: './job-spec-form.html',
  styleUrl: './job-spec-form.scss',
})
export class JobSpecForm {
  readonly spec = input.required<FieldTree<JobSpecDraft>>();
  readonly withStartTime = input(true);
  readonly runPriority = input<JobPriority | null>(null);
  readonly submitShortcut = output();

  protected readonly id = `tf-job-spec-${String(nextId++)}`;
  protected readonly reasons = RETRY_REASONS;
  protected readonly limits = inject(WorkerLimitsSource).limits;
  private readonly format = inject(FORMAT_NUMBER);

  protected readonly memoryPlaceholder = computed(() =>
    this.placeholderOf(this.limits()?.memoryMiB),
  );
  protected readonly cpuPlaceholder = computed(() => this.placeholderOf(this.limits()?.cpuCores));

  protected readonly inheritedPriority = computed(() => {
    const priority = this.runPriority();
    return priority === null
      ? null
      : $localize`:@@jobSpec.priority.fromRun:как у run-а (${PRIORITY_TEXT[priority]}:priority:)`;
  });

  protected readonly errorCount = computed(() => {
    const state = this.spec()();
    return state.touched() ? state.errorSummary().length : 0;
  });

  protected readonly startsAt = computed(() => this.spec().startMode().value() === 'at');
  protected readonly atLeastOnce = computed(() => this.spec().mode().value() === 'at-least-once');
  protected readonly holds = computed(() => this.spec().hold().value());
  private readonly now = toSignal(inject(Clock).now$, { initialValue: Date.now() });

  protected readonly startAtInPast = computed(() => {
    if (!this.startsAt()) {
      return false;
    }
    const startAt = this.spec().startAt().value();
    return startAt !== '' && Date.parse(startAt) <= this.now();
  });

  constructor() {
    inject(WorkerLimitsSource).refresh();
  }

  private placeholderOf(bounds: LimitBounds | undefined): string {
    return bounds === undefined ? LIMIT_DEFAULT_TEXT : formatRange(bounds.byDefault, this.format);
  }
}
