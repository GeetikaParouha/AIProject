import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthenticatedUser, LoginResponse } from './auth.models';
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

describe('AuthService', () => {
  let auth: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
  });

  it('stores the user and access token after login', () => {
    let received: AuthenticatedUser | undefined;
    auth
      .login({ email: user.email, password: 'Password1!' })
      .subscribe((value) => (received = value));

    const request = http.expectOne('/api/v1/auth/login');
    expect(request.request.method).toBe('POST');
    request.flush(session('access-1'));

    expect(received).toEqual(user);
    expect(auth.isAuthenticated()).toBe(true);
    expect(auth.accessToken()).toBe('access-1');
    expect(auth.user()).toEqual(user);
  });

  it('shares a single in-flight refresh request between concurrent callers', () => {
    const results: LoginResponse[] = [];
    auth.refreshSession().subscribe((value) => results.push(value));
    auth.refreshSession().subscribe((value) => results.push(value));

    const request = http.expectOne('/api/v1/auth/refresh');
    expect(request.request.method).toBe('POST');
    request.flush(session('access-2'));

    expect(results).toHaveLength(2);
    expect(auth.accessToken()).toBe('access-2');
    expect(auth.isAuthenticated()).toBe(true);
  });

  it('clears the session when refresh fails', () => {
    auth.login({ email: user.email, password: 'Password1!' }).subscribe();
    http.expectOne('/api/v1/auth/login').flush(session('access-1'));

    let failed = false;
    auth.refreshSession().subscribe({ error: () => (failed = true) });
    http
      .expectOne('/api/v1/auth/refresh')
      .flush(
        { status: 401, code: 'AUTH_INVALID_REFRESH_TOKEN' },
        { status: 401, statusText: 'Unauthorized' },
      );

    expect(failed).toBe(true);
    expect(auth.isAuthenticated()).toBe(false);
    expect(auth.user()).toBeNull();
    expect(auth.accessToken()).toBeNull();
  });

  it('clears the session after logout succeeds', () => {
    auth.login({ email: user.email, password: 'Password1!' }).subscribe();
    http.expectOne('/api/v1/auth/login').flush(session('access-1'));

    let loggedOut = false;
    auth.logout().subscribe(() => (loggedOut = true));
    const request = http.expectOne('/api/v1/auth/logout');
    expect(request.request.method).toBe('POST');
    request.flush(null, { status: 204, statusText: 'No Content' });

    expect(loggedOut).toBe(true);
    expect(auth.isAuthenticated()).toBe(false);
  });

  it('calls the forgot-password and reset-password endpoints', () => {
    auth.forgotPassword({ email: user.email }).subscribe();
    const forgot = http.expectOne('/api/v1/auth/forgot-password');
    expect(forgot.request.body).toEqual({ email: user.email });
    forgot.flush(
      {
        message: 'If an account exists for that email, password reset instructions have been sent.',
      },
      { status: 202, statusText: 'Accepted' },
    );

    auth
      .resetPassword({ userId: 'user-1', token: 'reset-token', newPassword: 'NewPassword1!' })
      .subscribe();
    const reset = http.expectOne('/api/v1/auth/reset-password');
    expect(reset.request.body).toEqual({
      userId: 'user-1',
      token: 'reset-token',
      newPassword: 'NewPassword1!',
    });
    reset.flush(null, { status: 204, statusText: 'No Content' });
  });
});
