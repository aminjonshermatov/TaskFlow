import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { API_ERROR_MESSAGES, ApiError, otherStatusMessage, toUserError } from './api-error';

function response(status: number, error: unknown): HttpErrorResponse {
  return new HttpErrorResponse({ status, error, headers: new HttpHeaders(), url: '/api/jobs' });
}

describe('ApiError.from', () => {
  it('reads a ValidationProblem as field errors', () => {
    const error = ApiError.from(
      response(400, {
        title: 'One or more validation errors occurred.',
        status: 400,
        errors: { 'Retry.MaxAttempts': ['Max attempts must be between 1 and 10.'] },
      }),
    );

    expect(error.kind).toBe('validation');
    expect(error.fieldErrors).toEqual({
      'Retry.MaxAttempts': ['Max attempts must be between 1 and 10.'],
    });
  });

  it('reads ProblemDetails, including a body that arrived as text', () => {
    const error = ApiError.from(
      response(
        409,
        JSON.stringify({ title: 'Conflict', detail: 'The job is already finished.', status: 409 }),
      ),
    );

    expect(error.kind).toBe('problem');
    expect(error.status).toBe(409);
    expect(error.detail).toBe('The job is already finished.');
    expect(error.userError).toEqual({
      message: API_ERROR_MESSAGES.conflict,
      detail: 'The job is already finished.',
    });
  });

  it('treats a 400 without field errors as a problem, not validation', () => {
    expect(ApiError.from(response(400, { title: 'Bad Request', status: 400 })).kind).toBe(
      'problem',
    );
  });

  it('treats status 0 as a network error', () => {
    const error = ApiError.from(response(0, new ProgressEvent('error')));

    expect(error.kind).toBe('network');
    expect(error.cause).toBeInstanceOf(HttpErrorResponse);
  });

  it('survives a body that is not ProblemDetails', () => {
    const error = ApiError.from(response(502, '<html>Bad gateway</html>'));

    expect(error.kind).toBe('problem');
    expect(error.title).toBeNull();
    expect(error.message).toBe('HTTP 502');
  });

  it.each([
    [0, API_ERROR_MESSAGES.network],
    [400, API_ERROR_MESSAGES.badRequest],
    [404, API_ERROR_MESSAGES.notFound],
    [409, API_ERROR_MESSAGES.conflict],
    [422, API_ERROR_MESSAGES.unprocessable],
    [500, API_ERROR_MESSAGES.server],
    [502, API_ERROR_MESSAGES.server],
    [503, API_ERROR_MESSAGES.unavailable],
    [418, otherStatusMessage(418)],
  ])('speaks its own words for status %i, never the API text', (status, message) => {
    const error = ApiError.from(response(status, { title: 'Some English title', status }));

    expect(error.userMessage).toBe(message);
    expect(error.userMessage).not.toContain('Some English title');
  });

  it('takes only the occurrence detail, never the title of the problem type', () => {
    expect(
      ApiError.from(response(409, { title: 'Conflict', detail: 'Finished.' })).serverDetail,
    ).toBe('Finished.');
    expect(
      ApiError.from(response(404, { title: 'Not Found', status: 404 })).serverDetail,
    ).toBeNull();
    expect(ApiError.from(response(502, '<html>')).serverDetail).toBeNull();
  });

  it('turns anything thrown into a user error', () => {
    expect(toUserError(new Error('boom'))).toEqual({
      message: API_ERROR_MESSAGES.unexpected,
      detail: 'boom',
    });
    expect(toUserError('nope')).toEqual({ message: API_ERROR_MESSAGES.unexpected, detail: null });
  });
});
