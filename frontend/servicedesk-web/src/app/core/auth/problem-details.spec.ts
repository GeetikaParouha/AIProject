import { HttpErrorResponse } from '@angular/common/http';
import { parseProblemDetails } from './problem-details';

describe('parseProblemDetails', () => {
  it('maps a ProblemDetails response including code, trace id and field errors', () => {
    const error = new HttpErrorResponse({
      status: 400,
      error: {
        status: 400,
        code: 'AUTH_VALIDATION_FAILED',
        title: 'Check your details',
        detail: 'One or more fields need attention.',
        traceId: 'trace-123',
        errors: { email: ['Email is required.'], ignored: 'not-an-array' },
      },
    });

    expect(parseProblemDetails(error)).toEqual({
      status: 400,
      code: 'AUTH_VALIDATION_FAILED',
      title: 'Check your details',
      detail: 'One or more fields need attention.',
      traceId: 'trace-123',
      errors: { email: ['Email is required.'] },
    });
  });

  it('fills safe defaults for network failures and non-HTTP errors', () => {
    const network = parseProblemDetails(new HttpErrorResponse({ status: 0 }));
    expect(network.status).toBe(0);
    expect(network.code).toBe('NETWORK_ERROR');
    expect(network.detail).toContain('Unable to reach ServiceDesk');

    const unexpected = parseProblemDetails(new Error('boom'));
    expect(unexpected.status).toBe(0);
    expect(unexpected.code).toBe('CLIENT_ERROR');
  });

  it('uses status-based fallbacks when the body is not a ProblemDetails object', () => {
    const forbidden = parseProblemDetails(
      new HttpErrorResponse({ status: 403, error: '<html>forbidden</html>' }),
    );
    expect(forbidden.code).toBe('AUTH_FORBIDDEN');
    expect(forbidden.title).toBe('Access denied');
    expect(forbidden.errors).toEqual({});

    const server = parseProblemDetails(new HttpErrorResponse({ status: 503, error: null }));
    expect(server.code).toBe('INTERNAL_ERROR');
    expect(server.title).toBe('Service error');
  });

  it('prefers problem details status over the transport status when present', () => {
    const error = new HttpErrorResponse({
      status: 401,
      error: { status: 403, code: 'AUTH_FORBIDDEN', title: '  ', detail: ' ' },
    });

    const parsed = parseProblemDetails(error);
    expect(parsed.status).toBe(403);
    expect(parsed.title).toBe('Access denied');
    expect(parsed.detail).toBe('You do not have permission to perform this action.');
  });
});
