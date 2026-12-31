import {
  type FieldTree,
  type ValidationError,
  applyEach,
  applyWhen,
  max,
  maxLength,
  min,
  required,
  schema,
  validate,
} from '@angular/forms/signals';
import type { RetryHttpRequest } from '@core/api/generated/models/retry-http-request';
import type { SubmitJobHttpRequest } from '@core/api/generated/models/submit-job-http-request';
import type { FormatNumber } from '@shared/format/number';
import type { JobHttpResponse } from '@core/api/generated/models/job-http-response';
import {
  MAX_INPUTS,
  MAX_OUTPUTS,
  OUTPUT_NAME_PATTERN,
  type PathProblem,
  DEFAULT_INPUT_DIRECTORY,
  baseName,
  firstFileConflict,
  pathProblem,
  pathsOverlap,
  under,
} from '@entities/resource/model/resource-paths';
import type { JobPriority } from './job-priority';
import { DESCRIPTION_MAX_LENGTH, MAX_TAGS, NAME_MAX_LENGTH } from './job-tags';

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
  memoryMiB: { min: 16, max: 1_048_576 },
  cpuCores: { min: 0.1, max: 256 },
  maxAttempts: { min: 1, max: 10 },
  retryAttempts: { min: 2, max: 10 },
  backoffSeconds: { min: 0, max: 3_600 },
  holdMinutes: { min: 1, max: 60 },
} as const;

const DEFAULT_HOLD_MINUTES = 15;

const MILLIS_PER_CORE = 1000;

export const LIMIT_DEFAULT_TEXT = $localize`:@@limits.default:по умолчанию`;

export function coresOf(cpuMillis: number): number {
  return cpuMillis / MILLIS_PER_CORE;
}

export interface JobRetry {
  readonly maxAttempts: number;
  readonly retryOn: readonly RetryReason[];
  readonly backoffSeconds: number;
}

export interface JobInputSpec {
  readonly resourceId: string;
  readonly name: string;
  readonly files: readonly string[] | null;
  readonly path: string | null;
}

export interface JobOutputSpec {
  readonly name: string;
  readonly path: string;
}

export interface JobParamSpec {
  readonly name: string;
  readonly value: string;
}

export interface JobParamDraft {
  name: string;
  value: string;
}

export const PARAM_NAME_PATTERN = /^[a-z][a-z0-9_]{0,31}$/;
export const MAX_PARAMS = 32;
export const PARAM_VALUE_MAX = 1000;

export interface JobSpec {
  readonly command: string;
  readonly name: string | null;
  readonly description: string | null;
  readonly tags: readonly string[];
  readonly startAt: string | null;
  readonly timeoutSeconds: number;
  readonly memoryMiB: number | null;
  readonly cpuMillis: number | null;
  readonly holdMinutes: number | null;
  readonly priority: JobPriority | null;
  readonly retry: JobRetry;
  readonly inputs: readonly JobInputSpec[];
  readonly outputs: readonly JobOutputSpec[];
  readonly params: readonly JobParamSpec[];
}

export interface JobInputDraft {
  resourceId: string;
  name: string;
  files: readonly string[] | null;
  path: string;
  uploadId: string | null;
}

export interface JobOutputDraft {
  name: string;
  path: string;
}

export type JobSpecTerms = Pick<JobSpec, 'startAt' | 'timeoutSeconds' | 'retry'>;

export interface JobSpecDraft {
  command: string;
  name: string;
  description: string;
  tags: readonly string[];
  startMode: StartMode;
  startAt: string;
  timeoutSeconds: number;
  memoryMiB: number | null;
  cpuCores: number | null;
  priority: JobPriority | null;
  hold: boolean;
  holdMinutes: number;
  mode: DeliveryMode;
  maxAttempts: number;
  retryOn: Record<RetryReason, boolean>;
  backoffSeconds: number;
  inputs: JobInputDraft[];
  outputs: JobOutputDraft[];
  params: JobParamDraft[];
}

export function defaultJobSpecDraft(command = ''): JobSpecDraft {
  return {
    command,
    name: '',
    description: '',
    tags: [],
    startMode: 'now',
    startAt: '',
    timeoutSeconds: 60,
    memoryMiB: null,
    cpuCores: null,
    priority: 'normal',
    hold: false,
    holdMinutes: DEFAULT_HOLD_MINUTES,
    mode: 'at-most-once',
    maxAttempts: 3,
    retryOn: { lost: true, failed: false, timed_out: false },
    backoffSeconds: 10,
    inputs: [],
    outputs: [],
    params: [],
  };
}

export function inputPathOf(input: Pick<JobInputDraft, 'path'>): string {
  const path = input.path.trim();
  return path === '' ? DEFAULT_INPUT_DIRECTORY : path;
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
  const name = draft.name.trim();
  const description = draft.description.trim();
  return {
    command: draft.command,
    name: name === '' ? null : name,
    description: description === '' ? null : description,
    tags: draft.tags,
    startAt,
    timeoutSeconds: draft.timeoutSeconds,
    memoryMiB: draft.memoryMiB,
    cpuMillis: draft.cpuCores === null ? null : Math.round(draft.cpuCores * MILLIS_PER_CORE),
    holdMinutes: draft.hold ? draft.holdMinutes : null,
    priority: draft.priority,
    retry,
    inputs: draft.inputs.map((input) => {
      const path = input.path.trim();
      return {
        resourceId: input.resourceId,
        name: input.name,
        files: input.files,
        path: path === '' ? null : path,
      };
    }),
    outputs: draft.outputs.map((output) => ({
      name: output.name.trim(),
      path: output.path.trim(),
    })),
    params: draft.params.map((param) => ({ name: param.name.trim(), value: param.value })),
  };
}

export type ClonableJob = Pick<
  JobHttpResponse,
  | 'command'
  | 'name'
  | 'description'
  | 'tags'
  | 'startAt'
  | 'timeoutSeconds'
  | 'memoryMiB'
  | 'cpuMillis'
  | 'holdMinutes'
  | 'priority'
  | 'retry'
  | 'inputs'
  | 'outputs'
  | 'params'
>;

export function cloneSpec(job: ClonableJob, now: number): JobSpec {
  return {
    command: job.command,
    name: job.name ?? null,
    description: job.description ?? null,
    tags: [...job.tags],
    startAt: Date.parse(job.startAt) > now ? job.startAt : null,
    timeoutSeconds: job.timeoutSeconds,
    memoryMiB: job.memoryMiB,
    cpuMillis: job.cpuMillis,
    holdMinutes: job.holdMinutes,
    priority: job.priority,
    retry: {
      maxAttempts: job.retry.maxAttempts,
      retryOn: [...job.retry.retryOn],
      backoffSeconds: job.retry.backoffSeconds,
    },
    inputs: (job.inputs ?? []).flatMap((input): JobInputSpec[] =>
      input.parentKey === null && input.resourceId !== null
        ? [
            {
              resourceId: input.resourceId,
              name: input.resource?.name ?? input.resourceId,
              files: input.resource?.files ?? null,
              path: input.path,
            },
          ]
        : [],
    ),
    outputs: (job.outputs ?? []).map((output) => ({ name: output.name, path: output.path })),
    params: paramsOf(job.params),
  };
}

export function paramsOf(
  params: Readonly<Record<string, string>> | null | undefined,
): JobParamSpec[] {
  return Object.entries(params ?? {})
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([name, value]) => ({ name, value }));
}

export function specFromRequest(request: SubmitJobHttpRequest): JobSpec {
  return {
    command: request.command,
    name: request.name ?? null,
    description: request.description ?? null,
    tags: [...(request.tags ?? [])],
    startAt: null,
    timeoutSeconds: request.timeoutSeconds,
    memoryMiB: request.memoryMiB ?? null,
    cpuMillis: request.cpuMillis ?? null,
    holdMinutes: request.holdMinutes ?? null,
    priority: request.priority ?? null,
    retry: {
      maxAttempts: request.retry?.maxAttempts ?? 1,
      retryOn: [...(request.retry?.retryOn ?? [])],
      backoffSeconds: request.retry?.backoffSeconds ?? 0,
    },
    inputs: (request.inputs ?? []).map((input) => ({
      resourceId: input.resourceId,
      name: input.resourceId,
      files: null,
      path: input.path ?? null,
    })),
    outputs: (request.outputs ?? []).map((output) => ({ name: output.name, path: output.path })),
    params: paramsOf(request.params),
  };
}

export function specToDraft(spec: JobSpec): JobSpecDraft {
  const defaults = defaultJobSpecDraft();
  const atMostOnce = spec.retry.maxAttempts <= 1;
  return {
    command: spec.command,
    name: spec.name ?? '',
    description: spec.description ?? '',
    tags: spec.tags,
    startMode: spec.startAt === null ? 'now' : 'at',
    startAt: spec.startAt === null ? '' : toLocalDateTimeInput(new Date(spec.startAt)),
    timeoutSeconds: spec.timeoutSeconds,
    memoryMiB: spec.memoryMiB,
    cpuCores: spec.cpuMillis === null ? null : coresOf(spec.cpuMillis),
    priority: spec.priority ?? defaults.priority,
    hold: spec.holdMinutes !== null,
    holdMinutes: spec.holdMinutes ?? defaults.holdMinutes,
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
    inputs: spec.inputs.map((input) => ({
      resourceId: input.resourceId,
      name: input.name,
      files: input.files,
      path: input.path ?? '',
      uploadId: null,
    })),
    outputs: spec.outputs.map((output) => ({ ...output })),
    params: spec.params.map((param) => ({ ...param })),
  };
}

export function toSubmitRequest(spec: JobSpec): SubmitJobHttpRequest {
  return {
    command: spec.command,
    ...(spec.name === null ? {} : { name: spec.name }),
    ...(spec.description === null ? {} : { description: spec.description }),
    ...(spec.tags.length === 0 ? {} : { tags: [...spec.tags] }),
    startAt: spec.startAt,
    timeoutSeconds: spec.timeoutSeconds,
    ...(spec.memoryMiB === null ? {} : { memoryMiB: spec.memoryMiB }),
    ...(spec.cpuMillis === null ? {} : { cpuMillis: spec.cpuMillis }),
    ...(spec.holdMinutes === null ? {} : { holdMinutes: spec.holdMinutes }),
    ...(spec.priority === null ? {} : { priority: spec.priority }),
    retry: {
      maxAttempts: spec.retry.maxAttempts,
      retryOn: [...spec.retry.retryOn],
      backoffSeconds: spec.retry.backoffSeconds,
    },
    ...(spec.inputs.length === 0
      ? {}
      : {
          inputs: spec.inputs.map((input) => ({
            resourceId: input.resourceId,
            ...(input.path === null ? {} : { path: input.path }),
          })),
        }),
    ...(spec.outputs.length === 0
      ? {}
      : { outputs: spec.outputs.map((output) => ({ ...output })) }),
    ...(spec.params.length === 0
      ? {}
      : { params: Object.fromEntries(spec.params.map((param) => [param.name, param.value])) }),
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

export function pathMessage(problem: PathProblem): string {
  switch (problem) {
    case 'empty':
      return $localize`:@@jobSpec.path.empty:Укажите путь.`;
    case 'tooLong':
      return $localize`:@@jobSpec.path.tooLong:Путь — не длиннее 255 символов.`;
    case 'notRelative':
      return $localize`:@@jobSpec.path.notRelative:Путь — относительно рабочего каталога, без «/» в начале и без «\\».`;
    case 'badSegment':
      return $localize`:@@jobSpec.path.badSegment:В пути не должно быть пустых частей, «.» и «..».`;
  }
}

function pathError(
  path: string,
  allowEmpty: boolean,
): ValidationError.WithoutFieldTree | undefined {
  const problem = allowEmpty && path.trim() === '' ? null : pathProblem(path.trim());
  return problem === null ? undefined : { kind: 'path', message: pathMessage(problem) };
}

export const jobSpecSchema = schema<JobSpecDraft>((spec) => {
  applyEach(spec.inputs, (input) => {
    validate(input.path, ({ value }) => pathError(value(), true));
  });
  validate(spec.inputs, ({ value }) => {
    const inputs = value();
    if (inputs.some((input) => input.resourceId === '')) {
      return {
        kind: 'inputsUploading',
        message: $localize`:@@jobSpec.inputs.uploading:Ждём загрузку входов: job создаётся, когда все они готовы. Не загрузившийся вход уберите или загрузите заново.`,
      };
    }
    if (inputs.length > MAX_INPUTS) {
      return {
        kind: 'tooManyInputs',
        message: $localize`:@@jobSpec.inputs.tooMany:Не больше ${MAX_INPUTS}:max: входов.`,
      };
    }
    const clash = firstFileConflict(
      inputs.flatMap((input) => (input.files ?? []).map((file) => under(inputPathOf(input), file))),
    );
    return clash === null
      ? undefined
      : {
          kind: 'inputsConflict',
          message: $localize`:@@jobSpec.inputs.conflict:Два входа кладут ${clash}:path: в рабочий каталог — или один как файл, а другой как папку. Задайте одному из них другой путь.`,
        };
  });

  applyEach(spec.params, (param) => {
    validate(param.name, ({ value }) =>
      PARAM_NAME_PATTERN.test(value().trim())
        ? undefined
        : {
            kind: 'paramName',
            message: $localize`:@@jobSpec.param.name:Имя — строчные латинские буквы, цифры и «_», с буквы, до 32 символов.`,
          },
    );
    validate(param.value, ({ value }) =>
      value().length <= PARAM_VALUE_MAX && !value().includes('\0')
        ? undefined
        : {
            kind: 'paramValue',
            message: $localize`:@@jobSpec.param.value:Значение — до ${PARAM_VALUE_MAX}:max: символов.`,
          },
    );
  });
  validate(spec.params, ({ value }) => {
    const params = value();
    if (params.length > MAX_PARAMS) {
      return {
        kind: 'tooManyParams',
        message: $localize`:@@jobSpec.params.tooMany:Не больше ${MAX_PARAMS}:max: параметров.`,
      };
    }
    const names = params.map((param) => param.name.trim());
    const duplicate = names.find((name, index) => name !== '' && names.indexOf(name) !== index);
    return duplicate === undefined
      ? undefined
      : {
          kind: 'paramsDuplicate',
          message: $localize`:@@jobSpec.params.duplicate:Два параметра с именем ${duplicate}:name:.`,
        };
  });

  applyEach(spec.outputs, (output) => {
    validate(output.name, ({ value }) =>
      OUTPUT_NAME_PATTERN.test(value().trim())
        ? undefined
        : {
            kind: 'outputName',
            message: $localize`:@@jobSpec.output.name:Имя выхода — от 1 до 64 символов: a–z, 0–9, «_» и «-».`,
          },
    );
    validate(output.path, ({ value }) => pathError(value(), false));
  });
  validate(spec.outputs, ({ value, valueOf }) => {
    const outputs = value();
    if (outputs.length > MAX_OUTPUTS) {
      return {
        kind: 'tooManyOutputs',
        message: $localize`:@@jobSpec.outputs.tooMany:Не больше ${MAX_OUTPUTS}:max: выходов.`,
      };
    }
    const names = outputs.map((output) => output.name.trim());
    const duplicate = names.find((name, index) => name !== '' && names.indexOf(name) !== index);
    if (duplicate !== undefined) {
      return {
        kind: 'outputsDuplicate',
        message: $localize`:@@jobSpec.outputs.duplicate:Два выхода с именем ${duplicate}:name:.`,
      };
    }
    const bases = outputs
      .map((output) => baseName(output.path.trim()))
      .filter((base) => base !== '');
    const sameBase = bases.find((base, index) => bases.indexOf(base) !== index);
    if (sameBase !== undefined) {
      return {
        kind: 'outputsSameName',
        message: $localize`:@@jobSpec.outputs.sameName:Два выхода заканчиваются на ${sameBase}:name:: выход упаковывается под своим именем, имена должны различаться.`,
      };
    }
    const inputPaths = valueOf(spec.inputs).map(inputPathOf);
    const clash = outputs
      .map((output) => output.path.trim())
      .find((path) => path !== '' && inputPaths.some((input) => pathsOverlap(path, input)));
    return clash === undefined
      ? undefined
      : {
          kind: 'outputOverlapsInput',
          message: $localize`:@@jobSpec.outputs.overlap:Путь выхода ${clash}:path: пересекается с каталогом входа.`,
        };
  });

  validate(spec.command, ({ value }) =>
    value().trim() === ''
      ? { kind: 'required', message: $localize`:@@jobSpec.command.required:Введите команду.` }
      : undefined,
  );

  maxLength(spec.name, NAME_MAX_LENGTH, {
    message: $localize`:@@jobSpec.name.tooLong:Имя — не длиннее ${NAME_MAX_LENGTH}:max: символов.`,
  });
  validate(spec.name, ({ value }) =>
    /\p{Cc}/u.test(value())
      ? { kind: 'nameControl', message: $localize`:@@jobSpec.name.oneLine:Имя — одной строкой.` }
      : undefined,
  );
  maxLength(spec.description, DESCRIPTION_MAX_LENGTH, {
    message: $localize`:@@jobSpec.description.tooLong:Описание — не длиннее ${DESCRIPTION_MAX_LENGTH}:max: символов.`,
  });
  validate(spec.tags, ({ value }) =>
    value().length > MAX_TAGS
      ? {
          kind: 'tooManyTags',
          message: $localize`:@@jobSpec.tags.tooMany:Не больше ${MAX_TAGS}:max: тегов.`,
        }
      : undefined,
  );

  required(spec.timeoutSeconds);
  min(spec.timeoutSeconds, JOB_LIMITS.timeoutSeconds.min);
  max(spec.timeoutSeconds, JOB_LIMITS.timeoutSeconds.max);

  min(spec.memoryMiB, JOB_LIMITS.memoryMiB.min);
  max(spec.memoryMiB, JOB_LIMITS.memoryMiB.max);
  validate(spec.memoryMiB, ({ value }) => {
    const memory = value();
    return memory === null || Number.isInteger(memory)
      ? undefined
      : {
          kind: 'memoryWhole',
          message: $localize`:@@jobSpec.memory.whole:Память — целое число MiB.`,
        };
  });
  min(spec.cpuCores, JOB_LIMITS.cpuCores.min);
  max(spec.cpuCores, JOB_LIMITS.cpuCores.max);

  applyWhen(
    spec,
    ({ value }) => value().hold,
    (when) => {
      required(when.holdMinutes);
      min(when.holdMinutes, JOB_LIMITS.holdMinutes.min);
      max(when.holdMinutes, JOB_LIMITS.holdMinutes.max);
      validate(when.holdMinutes, ({ value }) =>
        Number.isInteger(value())
          ? undefined
          : {
              kind: 'holdWhole',
              message: $localize`:@@jobSpec.hold.whole:Укажите целое число минут.`,
            },
      );
    },
  );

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
  | 'command'
  | 'name'
  | 'description'
  | 'tags'
  | 'startAt'
  | 'timeoutSeconds'
  | 'memoryMiB'
  | 'cpuCores'
  | 'holdMinutes'
  | 'priority'
  | 'maxAttempts'
  | 'retryOn'
  | 'backoffSeconds'
>;

const SERVER_ERROR_FIELDS: Readonly<Record<string, ServerErrorField>> = {
  command: 'command',
  name: 'name',
  description: 'description',
  tags: 'tags',
  startat: 'startAt',
  timeoutseconds: 'timeoutSeconds',
  memorymib: 'memoryMiB',
  cpumillis: 'cpuCores',
  holdminutes: 'holdMinutes',
  priority: 'priority',
  'retry.maxattempts': 'maxAttempts',
  'retry.retryon': 'retryOn',
  'retry.backoffseconds': 'backoffSeconds',
};

export function serverFieldMessage(field: ServerErrorField, format: FormatNumber): string {
  switch (field) {
    case 'command':
      return $localize`:@@jobSpec.server.command:Сервер не принял команду.`;
    case 'name':
      return $localize`:@@jobSpec.server.name:Сервер не принял имя.`;
    case 'description':
      return $localize`:@@jobSpec.server.description:Сервер не принял описание.`;
    case 'tags':
      return $localize`:@@jobSpec.server.tags:Сервер не принял теги.`;
    case 'startAt':
      return $localize`:@@jobSpec.server.startAt:Сервер не принял время запуска.`;
    case 'timeoutSeconds':
      return $localize`:@@jobSpec.server.timeout:Сервер не принял таймаут. Допустимо от ${format(JOB_LIMITS.timeoutSeconds.min)}:min: до ${format(JOB_LIMITS.timeoutSeconds.max)}:max: с.`;
    case 'memoryMiB':
      return $localize`:@@jobSpec.server.memory:Сервер не принял лимит памяти. Допустимо от ${format(JOB_LIMITS.memoryMiB.min)}:min: до ${format(JOB_LIMITS.memoryMiB.max)}:max: MiB.`;
    case 'cpuCores':
      return $localize`:@@jobSpec.server.cpu:Сервер не принял лимит CPU. Допустимо от ${format(JOB_LIMITS.cpuCores.min)}:min: до ${format(JOB_LIMITS.cpuCores.max)}:max: ядер.`;
    case 'holdMinutes':
      return $localize`:@@jobSpec.server.hold:Сервер не принял время хранения песочницы. Допустимо от ${format(JOB_LIMITS.holdMinutes.min)}:min: до ${format(JOB_LIMITS.holdMinutes.max)}:max: мин.`;
    case 'priority':
      return $localize`:@@jobSpec.server.priority:Сервер не принял приоритет.`;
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

const RESOURCE_ERROR_KEY = /^(inputs|outputs)(?:\[(\d+)\]\.(path|name))?$/;

function resourceFieldError(
  spec: FieldTree<JobSpecDraft>,
  key: string,
  detail: string,
): ServerFieldError | null {
  const match = RESOURCE_ERROR_KEY.exec(key);
  if (match === null) {
    return null;
  }
  const [, list, index, part] = match;
  const message = $localize`:@@jobSpec.server.resources:Сервер не принял входы или выходы.`;
  if (index === undefined || part === undefined) {
    return {
      kind: 'server',
      message,
      detail,
      fieldTree: list === 'inputs' ? spec.inputs : spec.outputs,
    };
  }
  const at = Number(index);
  if (list === 'inputs') {
    const input = spec.inputs[at];
    return input === undefined ? null : { kind: 'server', message, detail, fieldTree: input.path };
  }
  const output = spec.outputs[at];
  if (output === undefined) {
    return null;
  }
  return {
    kind: 'server',
    message,
    detail,
    fieldTree: part === 'name' ? output.name : output.path,
  };
}

export function jobSpecServerErrors(
  spec: FieldTree<JobSpecDraft>,
  errors: Readonly<Record<string, readonly string[]>>,
  format: FormatNumber,
): JobSpecServerErrors {
  const fieldErrors: ServerFieldError[] = [];
  const otherDetails: string[] = [];
  for (const [key, messages] of Object.entries(errors)) {
    const normalized = key.replace(/^\$\./, '').toLowerCase();
    const resourceError = resourceFieldError(spec, normalized, messages.join(' '));
    if (resourceError !== null) {
      fieldErrors.push(resourceError);
      continue;
    }
    const field = SERVER_ERROR_FIELDS[normalized];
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
