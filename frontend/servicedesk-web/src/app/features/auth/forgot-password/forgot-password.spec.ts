import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ForgotPassword } from './forgot-password';

describe('ForgotPassword', () => {
  let fixture: ComponentFixture<ForgotPassword>;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ForgotPassword],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ForgotPassword);
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
  });

  it('validates the email locally before calling the API', () => {
    fixture.componentInstance.submit();
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).textContent).toContain(
      'Enter your email address.',
    );
    http.expectNone('/api/v1/auth/forgot-password');
  });

  it('shows the generic confirmation returned by the API', () => {
    fixture.componentInstance.form.setValue({ email: 'employee@servicedesk.test' });
    fixture.componentInstance.submit();

    const request = http.expectOne('/api/v1/auth/forgot-password');
    expect(request.request.body).toEqual({ email: 'employee@servicedesk.test' });
    request.flush(
      {
        message: 'If an account exists for that email, password reset instructions have been sent.',
      },
      { status: 202, statusText: 'Accepted' },
    );
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('[role="status"]')?.textContent).toContain('Check your email');
    expect(element.textContent).not.toContain('form');
    expect(fixture.componentInstance.confirmation()).toContain('If an account exists');
  });

  it('shows an error alert when the request fails', () => {
    fixture.componentInstance.form.setValue({ email: 'employee@servicedesk.test' });
    fixture.componentInstance.submit();
    http.expectOne('/api/v1/auth/forgot-password').flush(
      {
        status: 429,
        code: 'RATE_LIMIT_EXCEEDED',
        title: 'Too many requests',
        detail: 'Wait and retry.',
      },
      { status: 429, statusText: 'Too Many Requests' },
    );
    fixture.detectChanges();

    const alert = (fixture.nativeElement as HTMLElement).querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Too many requests');
    expect(alert?.textContent).toContain('Wait and retry.');
    expect(fixture.componentInstance.confirmation()).toBeNull();
  });
});
