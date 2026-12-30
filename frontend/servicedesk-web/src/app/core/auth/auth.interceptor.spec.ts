import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthenticatedUser, LoginResponse } from './auth.models';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

const user: AuthenticatedUser = {
  id: 'user-1',
  email: 'employee@servicedesk.test',
  fullName: 'Erin Employee',
  employeeId: 'EMP-0001',
  roles: ['Employee'],
  permissions: [],
  teams: [],
  managedTeams: [],
};

function session(accessToken: string): LoginResponse {
  return { accessToken, expiresIn: 900, user };
}

describe('authInterceptor', () => {
  let http: HttpClient;
  let controller: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpClient);
    controller = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => {
    controller.verify();
    document.cookie = 'sd_csrf=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/';
  });

  function signIn(accessToken: string): void {
    auth.login({ email: user.email, password: 'Password1!' }).subscribe();
    controller.expectOne('/api/v1/auth/login').flush(session(accessToken));
  }

  it('attaches the bearer token to protected requests and CSRF to unsafe methods', () => {
    document.cookie = 'sd_csrf=csrf-value; path=/';
    signIn('access-1');

    http.get('/api/v1/users').subscribe();
    const getRequest = controller.expectOne('/api/v1/users');
    expect(getRequest.request.headers.get('Authorization')).toBe('Bearer access-1');
    expect(getRequest.request.headers.has('X-CSRF-Token')).toBe(false);
    getRequest.flush([]);

    http.post('/api/v1/users', {}).subscribe();
    const postRequest = controller.expectOne('/api/v1/users');
    expect(postRequest.request.headers.get('Authorization')).toBe('Bearer access-1');
    expect(postRequest.request.headers.get('X-CSRF-Token')).toBe('csrf-value');
    postRequest.flush({});
  });

  it('retries a protected GET once after a successful refresh', () => {
    signIn('expired-access');
    let received: unknown;
    http.get('/api/v1/auth/me').subscribe((value) => (received = value));

    const first = controller.expectOne('/api/v1/auth/me');
    first.flush(
      { status: 401, code: 'AUTH_TOKEN_EXPIRED' },
      { status: 401, statusText: 'Unauthorized' },
    );

    const refresh = controller.expectOne('/api/v1/auth/refresh');
    expect(refresh.request.headers.has('Authorization')).toBe(false);
    refresh.flush(session('fresh-access'));

    const retry = controller.expectOne('/api/v1/auth/me');
    expect(retry.request.headers.get('Authorization')).toBe('Bearer fresh-access');
    retry.flush(user);

    expect(received).toEqual(user);
  });

  it('does not retry more than once when the refreshed request still returns 401', () => {
    signIn('expired-access');
    let failedStatus: number | undefined;
    http
      .get('/api/v1/users')
      .subscribe({ error: (error: { status: number }) => (failedStatus = error.status) });

    controller
      .expectOne('/api/v1/users')
      .flush({ status: 401 }, { status: 401, statusText: 'Unauthorized' });
    controller.expectOne('/api/v1/auth/refresh').flush(session('fresh-access'));
    controller
      .expectOne('/api/v1/users')
      .flush({ status: 401 }, { status: 401, statusText: 'Unauthorized' });

    controller.expectNone('/api/v1/auth/refresh');
    expect(failedStatus).toBe(401);
  });

  it('does not attempt a refresh for non-GET requests that return 401', () => {
    signIn('access-1');
    let failedStatus: number | undefined;
    http
      .post('/api/v1/users', {})
      .subscribe({ error: (error: { status: number }) => (failedStatus = error.status) });

    controller
      .expectOne('/api/v1/users')
      .flush({ status: 401 }, { status: 401, statusText: 'Unauthorized' });

    controller.expectNone('/api/v1/auth/refresh');
    expect(failedStatus).toBe(401);
  });

  it('clears the session and surfaces the original error when refresh fails', () => {
    signIn('expired-access');
    let failedStatus: number | undefined;
    http
      .get('/api/v1/users')
      .subscribe({ error: (error: { status: number }) => (failedStatus = error.status) });

    controller
      .expectOne('/api/v1/users')
      .flush({ status: 401 }, { status: 401, statusText: 'Unauthorized' });
    controller
      .expectOne('/api/v1/auth/refresh')
      .flush({ status: 401 }, { status: 401, statusText: 'Unauthorized' });

    expect(failedStatus).toBe(401);
    expect(auth.isAuthenticated()).toBe(false);
  });
});
