import {
  type FieldTree,
  type ValidationError,
  applyWhen,
  max,
  min,
  required,
  schema,
  validate,
} from '@angular/forms/signals';
import type { RetryHttpRequest } from '@core/api/generated/models/retry-http-request';
import type { SubmitJobHttpRequest } from '@core/api/generated/models/submit-job-http-request';
import type { FormatNumber } from '@shared/format/number';
import type { Job } from './job';

export type RetryReason = NonNullable<RetryHttpRequest['retryOn']>[number];
export type DeliveryMode = 'at-most-once' | 'at-least-once';
export type StartMode = 'now' | 'at';

export const RETRY_REASONS = [
  'lost',
  'failed',
  'timed_out',
] as const satisfies readonly RetryReason[];

export const JOB_LIMITS = {
  timeoutSeconds: { min: 1, max: 86_400 },
  maxAttempts: { min: 1, max: 10 },
  retryAttempts: { min: 2, max: 10 },
  backoffSeconds: { min: 0, max: 3_600 },
} as const;

export interface JobRetry {
  readonly maxAttempts: number;
  readonly retryOn: readonly RetryReason[];
  readonly backoffSeconds: number;
}

export interface JobSpec {
  readonly command: string;
  readonly startAt: string | null;
  readonly timeoutSeconds: number;
  readonly retry: JobRetry;
}

export type JobSpecTerms = Omit<JobSpec, 'command'>;

export interface JobSpecDraft {
  command: string;
  startMode: StartMode;
  startAt: string;
  timeoutSeconds: number;
  mode: DeliveryMode;
  maxAttempts: number;
  retryOn: Record<RetryReason, boolean>;
  backoffSeconds: number;
}

export function defaultJobSpecDraft(command = ''): JobSpecDraft {
  return {
    command,
    startMode: 'now',
    startAt: '',
    timeoutSeconds: 60,
    mode: 'at-most-once',
    maxAttempts: 3,
    retryOn: { lost: true, failed: false, timed_out: false },
    backoffSeconds: 10,
  };
}

const LOCAL_DATE_TIME = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})(?::(\d{2})(?:\.(\d{1,3}))?)?$/;

export function parseLocalDateTime(value: string): Date | null {
  const match = LOCAL_DATE_TIME.exec(value);
  if (match === null) {
    return null;
  }
  const part = (index: number): number => Number(match[index] ?? 0);
  const [year, month, day, hours, minutes, seconds] = [
    part(1),
    part(2),
    part(3),
    part(4),
    part(5),
    part(6),
  ];
  if (hours > 23 || minutes > 59 || seconds > 59) {
    return null;
  }
  const milliseconds = Number((match[7] ?? '').padEnd(3, '0'));
  const date = new Date(year, month - 1, day, hours, minutes, seconds, milliseconds);
  const sameDay =
    date.getFullYear() === year && date.getMonth() === month - 1 && date.getDate() === day;
  return sameDay ? date : null;
}

export function draftToSpec(draft: JobSpecDraft): JobSpec {
  const startAt =
    draft.startMode === 'at' ? (parseLocalDateTime(draft.startAt)?.toISOString() ?? null) : null;
  const retry: JobRetry =
    draft.mode === 'at-most-once'
      ? { maxAttempts: 1, retryOn: [], backoffSeconds: 0 }
      : {
          maxAttempts: draft.maxAttempts,
          retryOn: RETRY_REASONS.filter((reason) => draft.retryOn[reason]),
          backoffSeconds: draft.backoffSeconds,
        };
  return { command: draft.command, startAt, timeoutSeconds: draft.timeoutSeconds, retry };
}

export type ClonableJob = Pick<Job, 'command' | 'startAt' | 'timeoutSeconds' | 'retry'>;

export function cloneSpec(job: ClonableJob, now: number): JobSpec {
  return {
    command: job.command,
    startAt: Date.parse(job.startAt) > now ? job.startAt : null,
    timeoutSeconds: job.timeoutSeconds,
    retry: {
      maxAttempts: job.retry.maxAttempts,
      retryOn: [...job.retry.retryOn],
      backoffSeconds: job.retry.backoffSeconds,
    },
  };
}

export function specToDraft(spec: JobSpec): JobSpecDraft {
  const defaults = defaultJobSpecDraft();
  const atMostOnce = spec.retry.maxAttempts <= 1;
  return {
    command: spec.command,
    startMode: spec.startAt === null ? 'now' : 'at',
    startAt: spec.startAt === null ? '' : toLocalDateTimeInput(new Date(spec.startAt)),
    timeoutSeconds: spec.timeoutSeconds,
    mode: atMostOnce ? 'at-most-once' : 'at-least-once',
    maxAttempts: atMostOnce ? defaults.maxAttempts : spec.retry.maxAttempts,
    retryOn: atMostOnce
      ? defaults.retryOn
      : {
          lost: spec.retry.retryOn.includes('lost'),
          failed: spec.retry.retryOn.includes('failed'),
          timed_out: spec.retry.retryOn.includes('timed_out'),
        },
    backoffSeconds: atMostOnce ? defaults.backoffSeconds : spec.retry.backoffSeconds,
  };
}

export function toSubmitRequest(spec: JobSpec): SubmitJobHttpRequest {
  return {
    command: spec.command,
    startAt: spec.startAt,
    timeoutSeconds: spec.timeoutSeconds,
    retry: {
      maxAttempts: spec.retry.maxAttempts,
      retryOn: [...spec.retry.retryOn],
      backoffSeconds: spec.retry.backoffSeconds,
    },
  };
}

export function termsOf(spec: JobSpec): JobSpecTerms {
  return { startAt: spec.startAt, timeoutSeconds: spec.timeoutSeconds, retry: spec.retry };
}

export function sameTerms(a: JobSpecTerms, b: JobSpecTerms): boolean {
  return (
    a.startAt === b.startAt &&
    a.timeoutSeconds === b.timeoutSeconds &&
    a.retry.maxAttempts === b.retry.maxAttempts &&
    a.retry.backoffSeconds === b.retry.backoffSeconds &&
    a.retry.retryOn.join() === b.retry.retryOn.join()
  );
}

export function toLocalDateTimeInput(date: Date): string {
  const pad = (value: number): string => String(value).padStart(2, '0');
  return `${String(date.getFullYear())}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`;
}

export const jobSpecSchema = schema<JobSpecDraft>((spec) => {
  validate(spec.command, ({ value }) =>
    value().trim() === ''
      ? { kind: 'required', message: $localize`:@@jobSpec.command.required:Введите команду.` }
      : undefined,
  );

  required(spec.timeoutSeconds);
  min(spec.timeoutSeconds, JOB_LIMITS.timeoutSeconds.min);
  max(spec.timeoutSeconds, JOB_LIMITS.timeoutSeconds.max);

  applyWhen(
    spec,
    ({ value }) => value().startMode === 'at',
    (when) => {
      const startAtMissing = $localize`:@@jobSpec.startAt.required:Укажите дату и время запуска.`;
      required(when.startAt, { message: startAtMissing });
      validate(when.startAt, ({ value }) =>
        value() !== '' && parseLocalDateTime(value()) === null
          ? { kind: 'startAtInvalid', message: startAtMissing }
          : undefined,
      );
    },
  );

  applyWhen(
    spec,
    ({ value }) => value().mode === 'at-least-once',
    (when) => {
      required(when.maxAttempts);
      min(when.maxAttempts, JOB_LIMITS.retryAttempts.min);
      max(when.maxAttempts, JOB_LIMITS.retryAttempts.max);
      required(when.backoffSeconds);
      min(when.backoffSeconds, JOB_LIMITS.backoffSeconds.min);
      max(when.backoffSeconds, JOB_LIMITS.backoffSeconds.max);
      validate(when.retryOn, ({ value }) =>
        RETRY_REASONS.some((reason) => value()[reason])
          ? undefined
          : {
              kind: 'retryOnEmpty',
              message: $localize`:@@jobSpec.retryOn.empty:Выберите хотя бы одну причину ретрая.`,
            },
      );
    },
  );
});

type ServerErrorField = keyof Pick<
  FieldTree<JobSpecDraft>,
  'command' | 'startAt' | 'timeoutSeconds' | 'maxAttempts' | 'retryOn' | 'backoffSeconds'
>;

const SERVER_ERROR_FIELDS: Readonly<Record<string, ServerErrorField>> = {
  command: 'command',
  startat: 'startAt',
  timeoutseconds: 'timeoutSeconds',
  'retry.maxattempts': 'maxAttempts',
  'retry.retryon': 'retryOn',
  'retry.backoffseconds': 'backoffSeconds',
};

export function serverFieldMessage(field: ServerErrorField, format: FormatNumber): string {
  switch (field) {
    case 'command':
      return $localize`:@@jobSpec.server.command:Сервер не принял команду.`;
    case 'startAt':
      return $localize`:@@jobSpec.server.startAt:Сервер не принял время запуска.`;
    case 'timeoutSeconds':
      return $localize`:@@jobSpec.server.timeout:Сервер не принял таймаут. Допустимо от ${format(JOB_LIMITS.timeoutSeconds.min)}:min: до ${format(JOB_LIMITS.timeoutSeconds.max)}:max: с.`;
    case 'maxAttempts':
      return $localize`:@@jobSpec.server.maxAttempts:Сервер не принял число попыток. Допустимо от ${format(JOB_LIMITS.retryAttempts.min)}:min: до ${format(JOB_LIMITS.retryAttempts.max)}:max:.`;
    case 'retryOn':
      return $localize`:@@jobSpec.server.retryOn:Сервер не принял причины ретрая.`;
    case 'backoffSeconds':
      return $localize`:@@jobSpec.server.backoff:Сервер не принял паузу. Допустимо от ${format(JOB_LIMITS.backoffSeconds.min)}:min: до ${format(JOB_LIMITS.backoffSeconds.max)}:max: с.`;
  }
}

export interface ServerFieldError extends ValidationError.WithFieldTree {
  readonly kind: 'server';
  readonly detail: string;
}

export interface JobSpecServerErrors {
  readonly fieldErrors: ServerFieldError[];
  readonly otherDetails: readonly string[];
}

export function jobSpecServerErrors(
  spec: FieldTree<JobSpecDraft>,
  errors: Readonly<Record<string, readonly string[]>>,
  format: FormatNumber,
): JobSpecServerErrors {
  const fieldErrors: ServerFieldError[] = [];
  const otherDetails: string[] = [];
  for (const [key, messages] of Object.entries(errors)) {
    const field = SERVER_ERROR_FIELDS[key.replace(/^\$\./, '').toLowerCase()];
    if (field === undefined) {
      otherDetails.push(...messages);
      continue;
    }
    fieldErrors.push({
      kind: 'server',
      message: serverFieldMessage(field, format),
      detail: messages.join(' '),
      fieldTree: spec[field],
    });
  }
  return { fieldErrors, otherDetails };
}
