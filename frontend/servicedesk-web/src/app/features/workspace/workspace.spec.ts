import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthenticatedUser } from '../../core/auth/auth.models';
import { Workspace } from './workspace';

const user: AuthenticatedUser = {
  id: 'user-1',
  email: 'agent@servicedesk.test',
  fullName: 'Alex Agent',
  employeeId: 'EMP-0002',
  roles: ['SupportAgent'],
  permissions: ['Support.ReadAll'],
  teams: [{ teamId: 'team-1', teamName: 'Service Desk', isLead: false }],
  managedTeams: [],
};

describe('Workspace', () => {
  let fixture: ComponentFixture<Workspace>;
  let http: HttpTestingController;
  let navigate: ReturnType<typeof vi.spyOn>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Workspace],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    http = TestBed.inject(HttpTestingController);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture = TestBed.createComponent(Workspace);
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
  });

  it('loads the current user from the protected API and renders their roles and permissions', () => {
    const request = http.expectOne('/api/v1/auth/me');
    expect(request.request.method).toBe('GET');
    request.flush(user);
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Alex Agent');
    expect(text).toContain('agent@servicedesk.test');
    expect(text).toContain('EMP-0002');
    expect(text).toContain('SupportAgent');
    expect(text).toContain('Support.ReadAll');
    expect(fixture.componentInstance.isLoading()).toBe(false);
  });

  it('signs out through the API and returns to the login screen', () => {
    http.expectOne('/api/v1/auth/me').flush(user);
    fixture.detectChanges();

    const button = (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>(
      'button.header-button',
    );
    button?.click();
    fixture.detectChanges();

    const request = http.expectOne('/api/v1/auth/logout');
    expect(request.request.method).toBe('POST');
    request.flush(null, { status: 204, statusText: 'No Content' });

    expect(navigate).toHaveBeenCalledWith(['/auth/login']);
  });

  it('redirects to login when the session is no longer valid', () => {
    http.expectOne('/api/v1/auth/me').flush(
      {
        status: 401,
        code: 'AUTH_UNAUTHENTICATED',
        title: 'Authentication required',
        detail: 'Sign in to continue.',
      },
      { status: 401, statusText: 'Unauthorized' },
    );
    fixture.detectChanges();

    expect(navigate).toHaveBeenCalledWith(['/auth/login'], {
      queryParams: { returnUrl: '/workspace' },
    });
  });

  it('shows a retryable error when loading the profile fails', () => {
    http
      .expectOne('/api/v1/auth/me')
      .flush(
        { status: 503, code: 'INTERNAL_ERROR', title: 'Service error', detail: 'Try again later.' },
        { status: 503, statusText: 'Service Unavailable' },
      );
    fixture.detectChanges();

    let text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Service error');
    expect(text).toContain('Try again');

    (fixture.nativeElement as HTMLElement)
      .querySelector<HTMLButtonElement>('button.primary-button')
      ?.click();
    http.expectOne('/api/v1/auth/me').flush(user);
    fixture.detectChanges();

    text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Alex Agent');
  });
});
