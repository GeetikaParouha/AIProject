import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from './app.routes';

describe('app routes', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()],
    });
  });

  it('redirects the root route to the sign-in screen', async () => {
    const harness = await RouterTestingHarness.create('/');
    const router = TestBed.inject(Router);

    expect(router.url).toBe('/auth/login');
    expect(harness.routeNativeElement?.textContent).toContain('Sign in');
    expect(harness.routeNativeElement?.querySelector('#login-email')).not.toBeNull();
  });

  it('sends unauthenticated visitors from the workspace to login with a return url', async () => {
    const harness = await RouterTestingHarness.create();
    const http = TestBed.inject(HttpTestingController);
    const router = TestBed.inject(Router);

    const navigation = router.navigateByUrl('/workspace');
    await new Promise((resolve) => setTimeout(resolve));
    http
      .expectOne('/api/v1/auth/refresh')
      .flush(
        { status: 401, code: 'AUTH_INVALID_REFRESH_TOKEN' },
        { status: 401, statusText: 'Unauthorized' },
      );
    await navigation;
    harness.detectChanges();

    expect(router.url).toBe('/auth/login?returnUrl=%2Fworkspace');
    expect(harness.routeNativeElement?.querySelector('#login-email')).not.toBeNull();
    http.verify();
  });

  it('renders the not-found screen for unknown routes', async () => {
    const harness = await RouterTestingHarness.create('/does-not-exist');
    const router = TestBed.inject(Router);

    expect(router.url).toBe('/not-found');
    expect(harness.routeNativeElement?.textContent).toContain('Page not found');
  });
});
