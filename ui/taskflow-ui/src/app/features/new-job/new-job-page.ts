import {
  Component,
  DestroyRef,
  Injector,
  PendingTasks,
  computed,
  inject,
  input,
  linkedSignal,
  untracked,
} from '@angular/core';
import {
  pendingUntilEvent,
  takeUntilDestroyed,
  toObservable,
  toSignal,
} from '@angular/core/rxjs-interop';
import { type TreeValidationResult, form, submit } from '@angular/forms/signals';
import { MatButton } from '@angular/material/button';
import { Router, RouterLink } from '@angular/router';
import { CONFIRM } from '@core/browser/confirm';
import { Api } from '@core/api/generated/api';
import { getJob } from '@core/api/generated/fn/jobs/get-job';
import { submitJob } from '@core/api/generated/fn/jobs/submit-job';
import { API_ERROR_MESSAGES, ApiError, toUserError } from '@core/http/api-error';
import { SHOWS_OWN_ERRORS } from '@core/http/request-options';
import { Clock } from '@core/time/clock';
import { JobsStore } from '@entities/job/data/jobs.store';
import { shortJobId } from '@entities/job/model/job';
import {
  type ClonableJob,
  type JobSpec,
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
import { EditorSettings } from '@shared/ui/code-editor/editor-settings';
import { ErrorText, type UserError } from '@shared/ui/error-text';
import {
  type Observable,
  Subject,
  catchError,
  combineLatest,
  firstValueFrom,
  map,
  of,
  startWith,
  switchMap,
} from 'rxjs';
import { IdempotencyKeys } from '@core/http/idempotency-keys';

const UNPROCESSABLE_ENTITY = 422;

export type CloneState =
  | { readonly kind: 'none' }
  | { readonly kind: 'loading' }
  | {
      readonly kind: 'ready';
      readonly id: string;
      readonly shortId: string;
      readonly spec: JobSpec;
    }
  | { readonly kind: 'failed'; readonly error: UserError };

const NO_CLONE: CloneState = { kind: 'none' };

export const INPUTS_NOT_READY_TITLE = 'An input resource cannot be used.';
export const INPUTS_NOT_READY_MESSAGE = $localize`:@@newJob.inputsNotReady:Вход нельзя использовать: ресурс удалён, просрочен или ещё не загружен. Уберите его или выберите другой.`;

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
  private readonly clock = inject(Clock);
  private readonly injector = inject(Injector);
  private created = false;

  readonly from = input<string>();

  private readonly retries = new Subject<void>();

  protected readonly clone = toSignal(
    combineLatest([toObservable(this.from), this.retries.pipe(startWith(undefined))]).pipe(
      switchMap(([id]) => this.load(id)),
    ),
    { initialValue: NO_CLONE },
  );

  private readonly editorSettings = inject(EditorSettings);

  private readonly initialDraft = computed(() => {
    const clone = this.clone();
    return clone.kind === 'ready'
      ? specToDraft(clone.spec)
      : defaultJobSpecDraft(untracked(() => this.editorSettings.value().template));
  });
  private readonly initial = computed(() => JSON.stringify(this.initialDraft()));

  private readonly draft = linkedSignal(() => this.initialDraft());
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
      JSON.stringify(this.draft()) === this.initial() ||
      this.confirm($localize`:@@newJob.leave:Job не создан. Уйти со страницы и потерять форму?`)
    );
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (!this.created && JSON.stringify(this.draft()) !== this.initial()) {
      event.preventDefault();
    }
  }

  protected retryClone(): void {
    this.retries.next();
  }

  private load(id: string | undefined): Observable<CloneState> {
    if (id === undefined || id === '') {
      return of({ kind: 'none' });
    }
    const job$: Observable<ClonableJob> = this.api
      .invoke(getJob, { jobId: id }, SHOWS_OWN_ERRORS)
      .pipe(pendingUntilEvent(this.injector));
    return job$.pipe(
      map((job): CloneState => ({
        kind: 'ready',
        id,
        shortId: shortJobId(id),
        spec: cloneSpec(job, this.clock.now()),
      })),
      startWith<CloneState>({ kind: 'loading' }),
      catchError((error: unknown) => of<CloneState>({ kind: 'failed', error: toUserError(error) })),
    );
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
    if (error.status === UNPROCESSABLE_ENTITY && error.title === INPUTS_NOT_READY_TITLE) {
      this.failure.set({ message: INPUTS_NOT_READY_MESSAGE, detail: error.serverDetail });
      return undefined;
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
