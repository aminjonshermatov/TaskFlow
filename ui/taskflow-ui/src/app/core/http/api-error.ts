import { type HttpErrorResponse, HttpStatusCode } from '@angular/common/http';
import type { HttpValidationProblemDetails } from '@core/api/generated/models/http-validation-problem-details';
import type { ProblemDetails } from '@core/api/generated/models/problem-details';
import type { UserError } from '@shared/ui/error-text';

export type ApiErrorKind = 'network' | 'validation' | 'problem';

const BAD_REQUEST: number = HttpStatusCode.BadRequest;
const NOT_FOUND: number = HttpStatusCode.NotFound;
const CONFLICT: number = HttpStatusCode.Conflict;
const UNPROCESSABLE_ENTITY: number = HttpStatusCode.UnprocessableEntity;
const INTERNAL_SERVER_ERROR: number = HttpStatusCode.InternalServerError;
const SERVICE_UNAVAILABLE: number = HttpStatusCode.ServiceUnavailable;

export const API_ERROR_MESSAGES = {
  network: $localize`:@@apiError.network:Нет связи с сервером. Проверьте подключение и повторите.`,
  unavailable: $localize`:@@apiError.unavailable:Сервис временно недоступен. Повторите чуть позже.`,
  badRequest: $localize`:@@apiError.badRequest:Сервер не принял запрос.`,
  notFound: $localize`:@@apiError.notFound:Не найдено.`,
  conflict: $localize`:@@apiError.conflict:Данные успели измениться. Обновите страницу и повторите.`,
  unprocessable: $localize`:@@apiError.unprocessable:Сервер не может выполнить этот запрос.`,
  server: $localize`:@@apiError.server:Ошибка на сервере. Повторите позже.`,
  unexpected: $localize`:@@apiError.unexpected:Что-то пошло не так. Повторите.`,
} as const;

export function otherStatusMessage(status: number): string {
  return $localize`:@@apiError.other:Не удалось выполнить запрос (код ${status}:status:).`;
}

export type FieldErrors = Readonly<Record<string, readonly string[]>>;

export class ApiError extends Error {
  override readonly name = 'ApiError';

  private constructor(
    readonly kind: ApiErrorKind,
    readonly status: number,
    readonly title: string | null,
    readonly detail: string | null,
    readonly fieldErrors: FieldErrors,
    options: ErrorOptions,
  ) {
    super(detail ?? title ?? `HTTP ${String(status)}`, options);
  }

  static from(response: HttpErrorResponse): ApiError {
    if (response.status === 0) {
      return new ApiError('network', 0, null, null, {}, { cause: response });
    }

    const problem = asProblem(response.error);
    const fieldErrors = problem?.errors ?? {};
    const kind =
      response.status === BAD_REQUEST && Object.keys(fieldErrors).length > 0
        ? 'validation'
        : 'problem';
    return new ApiError(
      kind,
      response.status,
      problem?.title ?? null,
      problem?.detail ?? null,
      fieldErrors,
      { cause: response },
    );
  }

  get userMessage(): string {
    if (this.kind === 'network') {
      return API_ERROR_MESSAGES.network;
    }
    switch (this.status) {
      case SERVICE_UNAVAILABLE:
        return API_ERROR_MESSAGES.unavailable;
      case BAD_REQUEST:
        return API_ERROR_MESSAGES.badRequest;
      case NOT_FOUND:
        return API_ERROR_MESSAGES.notFound;
      case CONFLICT:
        return API_ERROR_MESSAGES.conflict;
      case UNPROCESSABLE_ENTITY:
        return API_ERROR_MESSAGES.unprocessable;
      default:
        return this.status >= INTERNAL_SERVER_ERROR
          ? API_ERROR_MESSAGES.server
          : otherStatusMessage(this.status);
    }
  }

  get serverDetail(): string | null {
    return this.detail ?? this.title;
  }

  get userError(): UserError {
    return { message: this.userMessage, detail: this.serverDetail };
  }
}

export function toUserError(error: unknown): UserError {
  if (error instanceof ApiError) {
    return error.userError;
  }
  return {
    message: API_ERROR_MESSAGES.unexpected,
    detail: error instanceof Error ? error.message : null,
  };
}

type Problem = ProblemDetails & Partial<Pick<HttpValidationProblemDetails, 'errors'>>;

function asProblem(body: unknown): Problem | null {
  if (typeof body === 'string') {
    try {
      return asProblem(JSON.parse(body));
    } catch {
      return null;
    }
  }
  return typeof body === 'object' && body !== null && !Array.isArray(body) ? body : null;
}
