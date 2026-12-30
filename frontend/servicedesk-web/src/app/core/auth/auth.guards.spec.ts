import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  GuardResult,
  MaybeAsync,
  Router,
  RouterStateSnapshot,
  UrlTree,
  provideRouter,
} from '@angular/router';
import { firstValueFrom, isObservable, of, throwError } from 'rxjs';
import { AuthenticatedUser, LoginResponse } from './auth.models';
import { authGuard, guestGuard } from './auth.guards';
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

const session: LoginResponse = { accessToken: 'access-1', expiresIn: 900, user };

function runGuard(guard: typeof authGuard, url: string): MaybeAsync<GuardResult> {
  return TestBed.runInInjectionContext(() =>
    guard({} as ActivatedRouteSnapshot, { url } as RouterStateSnapshot),
  );
}

async function resolveGuardResult(result: MaybeAsync<GuardResult>): Promise<GuardResult> {
  return isObservable(result) ? await firstValueFrom(result) : await result;
}

describe('auth guards', () => {
  it('allows an authenticated user into a protected route', () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { isAuthenticated: () => true } },
      ],
    });

    expect(runGuard(authGuard, '/workspace')).toBe(true);
  });

  it('restores a session from the refresh cookie before allowing a protected route', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        {
          provide: AuthService,
          useValue: { isAuthenticated: () => false, refreshSession: () => of(session) },
        },
      ],
    });

    expect(await resolveGuardResult(runGuard(authGuard, '/workspace'))).toBe(true);
  });

  it('redirects unauthenticated users to login with the return url', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        {
          provide: AuthService,
          useValue: {
            isAuthenticated: () => false,
            refreshSession: () => throwError(() => new Error('no session')),
          },
        },
      ],
    });

    const result = await resolveGuardResult(runGuard(authGuard, '/workspace'));
    const router = TestBed.inject(Router);

    expect(result instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(result as UrlTree)).toBe('/auth/login?returnUrl=%2Fworkspace');
  });

  it('sends authenticated users away from guest-only routes', () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { isAuthenticated: () => true } },
      ],
    });

    const result = runGuard(guestGuard, '/auth/login');
    const router = TestBed.inject(Router);

    expect(result instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(result as UrlTree)).toBe('/workspace');
  });

  it('lets anonymous users open guest-only routes', () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { isAuthenticated: () => false } },
      ],
    });

    expect(runGuard(guestGuard, '/auth/login')).toBe(true);
  });
});
