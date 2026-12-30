import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from './app.routes';

describe('app routes', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter(routes)],
    });
  });

  it('redirects the root route to the login placeholder', async () => {
    const harness = await RouterTestingHarness.create('/');
    const router = TestBed.inject(Router);

    expect(router.url).toBe('/auth/login');
    expect(harness.routeNativeElement?.textContent).toContain('Sign-in is not available yet');
  });

  it('renders the not-found screen for unknown routes', async () => {
    const harness = await RouterTestingHarness.create('/does-not-exist');
    const router = TestBed.inject(Router);

    expect(router.url).toBe('/not-found');
    expect(harness.routeNativeElement?.textContent).toContain('Page not found');
  });
});
