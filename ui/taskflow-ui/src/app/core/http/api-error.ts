import { type HttpErrorResponse, HttpStatusCode } from '@angular/common/http';
import type { HttpValidationProblemDetails } from '@core/api/generated/models/http-validation-problem-details';
import type { ProblemDetails } from '@core/api/generated/models/problem-details';

export type ApiErrorKind = 'network' | 'validation' | 'problem';

const BAD_REQUEST: number = HttpStatusCode.BadRequest;
const SERVICE_UNAVAILABLE: number = HttpStatusCode.ServiceUnavailable;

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
      return $localize`:@@apiError.network:Нет связи с сервером. Проверьте подключение и повторите.`;
    }
    if (this.status === SERVICE_UNAVAILABLE) {
      return $localize`:@@apiError.unavailable:Сервис временно недоступен. Повторите чуть позже.`;
    }
    const reason = this.detail ?? this.title ?? '';
    return $localize`:@@apiError.problem:Ошибка сервера (${this.status}:status:): ${reason}:reason:`;
  }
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
