import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth.service';
import { CSRF_COOKIE_NAME, CSRF_HEADER_NAME, readCookie } from './csrf';

export const RETRIED_AFTER_REFRESH = new HttpContextToken<boolean>(() => false);

const PUBLIC_AUTH_PATHS = [
  '/api/v1/auth/login',
  '/api/v1/auth/refresh',
  '/api/v1/auth/logout',
  '/api/v1/auth/forgot-password',
  '/api/v1/auth/reset-password',
];

export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const auth = inject(AuthService);
  let outgoing = request;
  const method = outgoing.method.toUpperCase();

  if (!['GET', 'HEAD', 'OPTIONS'].includes(method)) {
    const csrfToken = readCookie(CSRF_COOKIE_NAME);
    if (csrfToken !== null && !outgoing.headers.has(CSRF_HEADER_NAME)) {
      outgoing = outgoing.clone({ setHeaders: { [CSRF_HEADER_NAME]: csrfToken } });
    }
  }

  const accessToken = auth.accessToken();
  if (
    accessToken !== null &&
    !outgoing.headers.has('Authorization') &&
    !isPublicAuthRequest(outgoing.url)
  ) {
    outgoing = outgoing.clone({ setHeaders: { Authorization: `Bearer ${accessToken}` } });
  }

  return next(outgoing).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401) {
        return throwError(() => error);
      }

      const canRetry =
        outgoing.method.toUpperCase() === 'GET' &&
        !isPublicAuthRequest(outgoing.url) &&
        !outgoing.context.get(RETRIED_AFTER_REFRESH);

      if (!canRetry) {
        return throwError(() => error);
      }

      return auth.refreshSession().pipe(
        switchMap(() => {
          const refreshedToken = auth.accessToken();
          if (refreshedToken === null) {
            return throwError(() => error);
          }

          const retryRequest = outgoing.clone({
            setHeaders: { Authorization: `Bearer ${refreshedToken}` },
            context: outgoing.context.set(RETRIED_AFTER_REFRESH, true),
          });

          return next(retryRequest);
        }),
      );
    }),
  );
};

function isPublicAuthRequest(url: string): boolean {
  const path = url.split('?')[0];
  return PUBLIC_AUTH_PATHS.some((publicPath) => path.endsWith(publicPath));
}
