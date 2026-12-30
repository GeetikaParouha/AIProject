import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthenticatedUser, LoginResponse } from '../../../core/auth/auth.models';
import { Login } from './login';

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

describe('Login', () => {
  let fixture: ComponentFixture<Login>;
  let http: HttpTestingController;
  let navigateByUrl: ReturnType<typeof vi.spyOn>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Login],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    http = TestBed.inject(HttpTestingController);
    navigateByUrl = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture = TestBed.createComponent(Login);
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
  });

  it('renders accessible email and password fields with a password visibility toggle', () => {
    const element = fixture.nativeElement as HTMLElement;
    const email = element.querySelector<HTMLInputElement>('#login-email');
    const password = element.querySelector<HTMLInputElement>('#login-password');

    expect(element.querySelector('label[for="login-email"]')?.textContent).toContain('Email');
    expect(element.querySelector('label[for="login-password"]')?.textContent).toContain('Password');
    expect(email?.type).toBe('email');
    expect(password?.type).toBe('password');

    fixture.componentInstance.togglePassword();
    fixture.detectChanges();
    expect(password?.type).toBe('text');
  });

  it('shows local validation messages and makes no request for an invalid form', () => {
    fixture.componentInstance.submit();
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('Enter your email address.');
    expect(element.textContent).toContain('Enter your password.');
    http.expectNone('/api/v1/auth/login');
    expect(navigateByUrl).not.toHaveBeenCalled();
  });

  it('signs in and navigates to the safe return url when one was provided', () => {
    fixture.componentRef.setInput('returnUrl', '/workspace?tab=account');
    fixture.componentInstance.form.setValue({
      email: 'employee@servicedesk.test',
      password: 'Password1!',
    });

    fixture.componentInstance.submit();
    expect(fixture.componentInstance.isSubmitting()).toBe(true);

    const request = http.expectOne('/api/v1/auth/login');
    expect(request.request.body).toEqual({
      email: 'employee@servicedesk.test',
      password: 'Password1!',
    });
    request.flush(session);

    expect(fixture.componentInstance.isSubmitting()).toBe(false);
    expect(navigateByUrl).toHaveBeenCalledWith('/workspace?tab=account');
  });

  it('ignores unsafe return urls and falls back to the workspace', () => {
    fixture.componentRef.setInput('returnUrl', '//evil.example/phish');
    fixture.componentInstance.form.setValue({
      email: 'employee@servicedesk.test',
      password: 'Password1!',
    });

    fixture.componentInstance.submit();
    http.expectOne('/api/v1/auth/login').flush(session);

    expect(navigateByUrl).toHaveBeenCalledWith('/workspace');
  });

  it('shows the server ProblemDetails message and field errors on failure', () => {
    fixture.componentInstance.form.setValue({
      email: 'employee@servicedesk.test',
      password: 'wrong-password',
    });

    fixture.componentInstance.submit();
    http.expectOne('/api/v1/auth/login').flush(
      {
        status: 401,
        code: 'AUTH_INVALID_CREDENTIALS',
        title: 'Invalid email or password',
        detail: 'The email or password is incorrect.',
        errors: { password: ['The password is incorrect.'] },
      },
      { status: 401, statusText: 'Unauthorized' },
    );
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'Invalid email or password',
    );
    expect(element.textContent).toContain('The password is incorrect.');
    expect(fixture.componentInstance.isSubmitting()).toBe(false);
    expect(navigateByUrl).not.toHaveBeenCalled();
  });
});
