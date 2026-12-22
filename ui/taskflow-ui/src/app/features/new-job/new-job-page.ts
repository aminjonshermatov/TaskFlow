import {
  Component,
  DestroyRef,
  PendingTasks,
  computed,
  effect,
  inject,
  input,
  linkedSignal,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { type TreeValidationResult, form, submit } from '@angular/forms/signals';
import { MatButton } from '@angular/material/button';
import { Router, RouterLink } from '@angular/router';
import { CONFIRM } from '@core/browser/confirm';
import { Api } from '@core/api/generated/api';
import { getJob } from '@core/api/generated/fn/jobs/get-job';
import { submitJob } from '@core/api/generated/fn/jobs/submit-job';
import { API_ERROR_MESSAGES, ApiError, toUserError } from '@core/http/api-error';
import { SHOWS_OWN_ERRORS } from '@core/http/request-options';
import { JobsStore } from '@entities/job/data/jobs.store';
import { shortJobId } from '@entities/job/model/job';
import {
  type ClonableJob,
  type JobSpecDraft,
  cloneSpec,
  defaultJobSpecDraft,
  draftToSpec,
  jobSpecSchema,
  jobSpecServerErrors,
  sameTerms,
  specToDraft,
  termsOf,
  toSubmitRequest,
} from '@entities/job/model/job-spec';
import { JobSpecForm } from '@entities/job/ui/job-spec-form';
import { JobSpecSummary } from '@entities/job/ui/job-spec-summary';
import { FORMAT_NUMBER } from '@shared/format/number';
import { ErrorText, type UserError } from '@shared/ui/error-text';
import { type Subscription, finalize, firstValueFrom } from 'rxjs';
import { IdempotencyKeys } from './idempotency-keys';

const UNPROCESSABLE_ENTITY = 422;

export type CloneState =
  | { readonly kind: 'none' }
  | { readonly kind: 'loading' }
  | { readonly kind: 'ready'; readonly id: string; readonly shortId: string }
  | { readonly kind: 'failed'; readonly error: UserError };

export const KEY_REUSED_MESSAGE = $localize`:@@newJob.keyReused:Ключ уже использован для другого запроса. Нажмите «Создать» ещё раз — уйдёт новый ключ.`;

@Component({
  selector: 'tf-new-job-page',
  imports: [ErrorText, JobSpecForm, JobSpecSummary, MatButton, RouterLink],
  host: { '(window:beforeunload)': 'onBeforeUnload($event)' },
  templateUrl: './new-job-page.html',
  styleUrl: './new-job-page.scss',
})
export default class NewJobPage {
  private readonly api = inject(Api);
  private readonly jobs = inject(JobsStore);
  private readonly router = inject(Router);
  private readonly confirm = inject(CONFIRM);
  private readonly destroyRef = inject(DestroyRef);
  private readonly pendingTasks = inject(PendingTasks);
  private readonly formatNumber = inject(FORMAT_NUMBER);
  private readonly keys = new IdempotencyKeys();
  private initial = JSON.stringify(defaultJobSpecDraft());
  private created = false;
  private cloneLoad: Subscription | null = null;

  readonly from = input<string>();
  protected readonly clone = signal<CloneState>({ kind: 'none' });

  private readonly draft = signal(defaultJobSpecDraft());
  protected readonly spec = form(this.draft, jobSpecSchema);
  protected readonly terms = computed(() => termsOf(draftToSpec(this.draft())), {
    equal: sameTerms,
  });
  protected readonly startUnset = computed(
    () => this.draft().startMode === 'at' && this.terms().startAt === null,
  );
  protected readonly failure = linkedSignal<JobSpecDraft, UserError | null>({
    source: this.draft,
    computation: () => null,
  });

  constructor() {
    effect(() => {
      const id = this.from();
      untracked(() => {
        this.startFrom(id);
      });
    });
  }

  async create(): Promise<void> {
    const done = this.pendingTasks.add();
    try {
      await submit(this.spec, async () => this.send());
    } finally {
      done();
    }
  }

  canLeave(): boolean {
    return (
      this.created ||
      JSON.stringify(this.draft()) === this.initial ||
      this.confirm($localize`:@@newJob.leave:Job не создан. Уйти со страницы и потерять форму?`)
    );
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (!this.created && JSON.stringify(this.draft()) !== this.initial) {
      event.preventDefault();
    }
  }

  private startFrom(id: string | undefined): void {
    this.cloneLoad?.unsubscribe();
    this.cloneLoad = null;
    this.keys.forget();
    if (id === undefined || id === '') {
      this.fill(defaultJobSpecDraft(), { kind: 'none' });
      return;
    }
    const cached = this.jobs.byId(id);
    if (cached !== undefined) {
      this.fillFrom(id, cached);
      return;
    }
    this.fill(defaultJobSpecDraft(), { kind: 'loading' });
    const done = this.pendingTasks.add();
    this.cloneLoad = this.api
      .invoke(getJob, { jobId: id }, SHOWS_OWN_ERRORS)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => {
          done();
        }),
      )
      .subscribe({
        next: (job) => {
          this.fillFrom(id, job);
        },
        error: (error: unknown) => {
          this.clone.set({ kind: 'failed', error: toUserError(error) });
        },
      });
  }

  private fillFrom(id: string, job: ClonableJob): void {
    this.fill(specToDraft(cloneSpec(job, Date.now())), {
      kind: 'ready',
      id,
      shortId: shortJobId(id),
    });
  }

  private fill(draft: JobSpecDraft, clone: CloneState): void {
    this.draft.set(draft);
    this.initial = JSON.stringify(draft);
    this.clone.set(clone);
  }

  private async send(): Promise<TreeValidationResult> {
    this.failure.set(null);
    const body = toSubmitRequest(draftToSpec(this.draft()));
    const key = this.keys.keyFor(body);
    try {
      const job = await firstValueFrom(
        this.api
          .invoke(submitJob, { 'Idempotency-Key': key, body }, SHOWS_OWN_ERRORS)
          .pipe(takeUntilDestroyed(this.destroyRef)),
      );
      this.keys.forget();
      this.created = true;
      this.jobs.upsert([job]);
      await this.router.navigate(['/jobs', job.id]);
      return undefined;
    } catch (error: unknown) {
      return this.failed(error);
    }
  }

  private failed(error: unknown): TreeValidationResult {
    if (!(error instanceof ApiError)) {
      if (this.destroyRef.destroyed) {
        return undefined;
      }
      throw error;
    }
    if (error.kind === 'validation') {
      const { fieldErrors, otherDetails } = jobSpecServerErrors(
        this.spec,
        error.fieldErrors,
        this.formatNumber,
      );
      if (otherDetails.length > 0) {
        this.failure.set({
          message: API_ERROR_MESSAGES.badRequest,
          detail: otherDetails.join(' '),
        });
      }
      return fieldErrors;
    }
    if (error.status === UNPROCESSABLE_ENTITY) {
      this.keys.forget();
      this.failure.set({ message: KEY_REUSED_MESSAGE, detail: error.serverDetail });
      return undefined;
    }
    this.failure.set(error.userError);
    return undefined;
  }
}
