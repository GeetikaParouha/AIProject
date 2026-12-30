import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ResetPassword } from './reset-password';

describe('ResetPassword', () => {
  let fixture: ComponentFixture<ResetPassword>;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ResetPassword],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ResetPassword);
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
  });

  it('explains when the reset link is incomplete', () => {
    const element = fixture.nativeElement as HTMLElement;

    expect(element.textContent).toContain('This reset link is incomplete');
    expect(element.querySelector('form')).toBeNull();
    expect(element.querySelector('a[href="/auth/forgot-password"]')).not.toBeNull();
  });

  it('validates password strength and confirmation before submitting', () => {
    fixture.componentRef.setInput('userId', 'user-1');
    fixture.componentRef.setInput('token', 'reset-token');
    fixture.detectChanges();

    fixture.componentInstance.form.setValue({ newPassword: 'weak', confirmPassword: 'different' });
    fixture.componentInstance.submit();
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Use at least 12 characters.');
    expect(text).toContain('The passwords do not match.');
    http.expectNone('/api/v1/auth/reset-password');
  });

  it('submits the reset request and shows completion', () => {
    fixture.componentRef.setInput('userId', 'user-1');
    fixture.componentRef.setInput('token', 'reset-token');
    fixture.detectChanges();

    fixture.componentInstance.form.setValue({
      newPassword: 'NewPassword1!',
      confirmPassword: 'NewPassword1!',
    });
    fixture.componentInstance.submit();

    const request = http.expectOne('/api/v1/auth/reset-password');
    expect(request.request.body).toEqual({
      userId: 'user-1',
      token: 'reset-token',
      newPassword: 'NewPassword1!',
    });
    request.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="status"]')?.textContent).toContain('Password updated');
    expect(element.querySelector('a[href="/auth/login"]')).not.toBeNull();
  });

  it('offers a new reset link when the token is rejected', () => {
    fixture.componentRef.setInput('userId', 'user-1');
    fixture.componentRef.setInput('token', 'expired-token');
    fixture.detectChanges();

    fixture.componentInstance.form.setValue({
      newPassword: 'NewPassword1!',
      confirmPassword: 'NewPassword1!',
    });
    fixture.componentInstance.submit();
    http.expectOne('/api/v1/auth/reset-password').flush(
      {
        status: 400,
        code: 'AUTH_INVALID_RESET_TOKEN',
        title: 'Invalid or expired password reset link',
        detail: 'Request a new reset link and try again.',
      },
      { status: 400, statusText: 'Bad Request' },
    );
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="alert"]')?.textContent).toContain(
      'Invalid or expired password reset link',
    );
    expect(element.querySelector('a[href="/auth/forgot-password"]')).not.toBeNull();
  });
});
