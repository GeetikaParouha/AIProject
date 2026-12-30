import { HttpErrorResponse } from '@angular/common/http';

export interface ProblemDetails {
  status: number;
  code: string;
  title: string;
  detail: string;
  traceId: string | null;
  errors: Record<string, string[]>;
}

/**
 * Normalizes any failed HTTP call (or unexpected client error) into the API ProblemDetails shape
 * so screens can show consistent, safe messages and map field-level validation errors.
 */
export function parseProblemDetails(error: unknown): ProblemDetails {
  if (!(error instanceof HttpErrorResponse)) {
    return {
      status: 0,
      code: 'CLIENT_ERROR',
      title: 'Something went wrong',
      detail: 'An unexpected error occurred. Try again.',
      traceId: null,
      errors: {},
    };
  }

  const payload = isRecord(error.error) ? error.error : null;
  const status = readStatus(payload, error.status);
  const title = readText(payload, 'title') ?? defaultTitle(status);
  const detail = readText(payload, 'detail') ?? defaultDetail(status);
  const code = readText(payload, 'code') ?? defaultCode(status);
  const traceId = readText(payload, 'traceId');

  return {
    status,
    code,
    title,
    detail,
    traceId,
    errors: readErrors(payload?.['errors']),
  };
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function readText(record: Record<string, unknown> | null, key: string): string | null {
  if (record === null) {
    return null;
  }

  const value = record[key];
  if (typeof value !== 'string') {
    return null;
  }

  const trimmed = value.trim();
  return trimmed.length > 0 ? trimmed : null;
}

function readStatus(record: Record<string, unknown> | null, fallback: number): number {
  const value = record?.['status'];
  return typeof value === 'number' && Number.isFinite(value) ? value : fallback;
}

function readErrors(value: unknown): Record<string, string[]> {
  if (!isRecord(value)) {
    return {};
  }

  const errors: Record<string, string[]> = {};
  for (const [field, messages] of Object.entries(value)) {
    if (!Array.isArray(messages)) {
      continue;
    }

    const cleaned = messages
      .filter((message): message is string => typeof message === 'string')
      .map((message) => message.trim())
      .filter((message) => message.length > 0);

    if (cleaned.length > 0) {
      errors[field] = cleaned;
    }
  }

  return errors;
}

function defaultCode(status: number): string {
  switch (status) {
    case 0:
      return 'NETWORK_ERROR';
    case 400:
      return 'VALIDATION_FAILED';
    case 401:
      return 'AUTH_UNAUTHENTICATED';
    case 403:
      return 'AUTH_FORBIDDEN';
    case 404:
      return 'NOT_FOUND';
    case 409:
      return 'CONFLICT';
    case 412:
      return 'PRECONDITION_FAILED';
    case 428:
      return 'PRECONDITION_REQUIRED';
    case 429:
      return 'RATE_LIMIT_EXCEEDED';
    default:
      return status >= 500 ? 'INTERNAL_ERROR' : 'REQUEST_FAILED';
  }
}

function defaultTitle(status: number): string {
  switch (status) {
    case 0:
      return 'Service unavailable';
    case 400:
      return 'Check your details';
    case 401:
      return 'Authentication required';
    case 403:
      return 'Access denied';
    case 404:
      return 'Not found';
    case 409:
      return 'Request conflict';
    case 429:
      return 'Too many requests';
    default:
      return status >= 500 ? 'Service error' : 'Request failed';
  }
}

function defaultDetail(status: number): string {
  switch (status) {
    case 0:
      return 'Unable to reach ServiceDesk. Check your connection and try again.';
    case 400:
      return 'One or more fields need attention.';
    case 401:
      return 'Sign in to continue.';
    case 403:
      return 'You do not have permission to perform this action.';
    case 404:
      return 'The requested resource does not exist.';
    case 429:
      return 'Too many requests were sent. Wait and try again.';
    default:
      return status >= 500
        ? 'The request could not be completed. Try again later.'
        : 'The request could not be completed.';
  }
}
