import { HttpErrorResponse } from '@angular/common/http';

/** RFC 7807 problem details as returned by the API (`application/problem+json`). */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  errors?: Record<string, string[]>;
}

/** Normalised API failure: `message` is always human readable and safe to show inline. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
    readonly title: string | null = null,
    readonly detail: string | null = null,
    readonly errors: Readonly<Record<string, readonly string[]>> = {},
  ) {
    super(message);
    this.name = 'ApiError';
  }

  /** Flat list of validation messages, prefixed by the field name (e.g. `version: must be semver`). */
  get fieldMessages(): string[] {
    return Object.entries(this.errors).flatMap(([field, messages]) =>
      messages.map((m) => (field && field !== '$' && !m.toLowerCase().startsWith(field.toLowerCase()) ? `${field}: ${m}` : m)),
    );
  }

  get isNotFound(): boolean {
    return this.status === 404;
  }
}

function isProblem(value: unknown): value is ProblemDetails {
  return typeof value === 'object' && value !== null && ('title' in value || 'detail' in value || 'errors' in value);
}

function normaliseErrors(value: unknown): Record<string, string[]> {
  if (typeof value !== 'object' || value === null) {
    return {};
  }
  const result: Record<string, string[]> = {};
  for (const [key, messages] of Object.entries(value as Record<string, unknown>)) {
    const list = Array.isArray(messages) ? messages : [messages];
    result[key] = list.filter((m): m is string => typeof m === 'string');
  }
  return result;
}

/** Maps any HTTP failure (problem+json, plain text, network) to an {@link ApiError}. */
export function toApiError(error: unknown): ApiError {
  if (error instanceof ApiError) {
    return error;
  }
  if (!(error instanceof HttpErrorResponse)) {
    return new ApiError(0, error instanceof Error ? error.message : 'Unexpected error');
  }
  if (error.status === 0) {
    return new ApiError(0, 'Cannot reach the MCP Store API. Check your connection and that the backend is running.');
  }

  let body: unknown = error.error;
  if (typeof body === 'string') {
    try {
      body = JSON.parse(body);
    } catch {
      /* plain text body */
    }
  }

  if (isProblem(body)) {
    const errors = normaliseErrors(body.errors);
    const fieldMessages = Object.values(errors).flat();
    const detail = body.detail?.trim() || null;
    const title = body.title?.trim() || null;
    const message = detail ?? (fieldMessages.length ? fieldMessages.join('; ') : null) ?? title ?? `HTTP ${error.status}`;
    return new ApiError(error.status, message, title, detail, errors);
  }
  if (typeof body === 'string' && body.trim()) {
    return new ApiError(error.status, body.trim(), null, body.trim());
  }
  return new ApiError(error.status, error.statusText && error.statusText !== 'OK' ? `${error.status} ${error.statusText}` : `HTTP ${error.status}`);
}
