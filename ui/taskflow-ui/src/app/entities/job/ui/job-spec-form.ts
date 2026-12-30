import { Component, computed, inject, input, output } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { type FieldTree, FormField } from '@angular/forms/signals';
import { Clock } from '@core/time/clock';
import { FieldErrors } from '@shared/forms/field-errors';
import { CodeEditor } from '@shared/ui/code-editor/code-editor';
import { type JobSpecDraft, LIMIT_DEFAULT_TEXT, RETRY_REASONS } from '../model/job-spec';
import { NumberPipe } from '@shared/format/number.pipe';
import { JobResourcesFields } from './job-resources-fields';
import { JobParamsFields } from './job-params-fields';
import { JobTagInput } from './job-tag-input';

let nextId = 0;

@Component({
  selector: 'tf-job-spec-form',
  imports: [
    CodeEditor,
    FieldErrors,
    FormField,
    JobParamsFields,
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
  readonly submitShortcut = output();

  protected readonly id = `tf-job-spec-${String(nextId++)}`;
  protected readonly reasons = RETRY_REASONS;
  protected readonly limitDefault = LIMIT_DEFAULT_TEXT;

  protected readonly errorCount = computed(() => {
    const state = this.spec()();
    return state.touched() ? state.errorSummary().length : 0;
  });

  protected readonly startsAt = computed(() => this.spec().startMode().value() === 'at');
  protected readonly atLeastOnce = computed(() => this.spec().mode().value() === 'at-least-once');
  private readonly now = toSignal(inject(Clock).now$, { initialValue: Date.now() });

  protected readonly startAtInPast = computed(() => {
    if (!this.startsAt()) {
      return false;
    }
    const startAt = this.spec().startAt().value();
    return startAt !== '' && Date.parse(startAt) <= this.now();
  });
}
