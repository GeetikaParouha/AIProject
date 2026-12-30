import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, finalize, map, shareReplay, tap } from 'rxjs';
import {
  AuthenticatedUser,
  ForgotPasswordRequest,
  ForgotPasswordResponse,
  LoginRequest,
  LoginResponse,
  ResetPasswordRequest,
} from './auth.models';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly accessTokenState = signal<string | null>(null);
  private readonly userState = signal<AuthenticatedUser | null>(null);
  private refreshRequest$: Observable<LoginResponse> | null = null;

  readonly user = this.userState.asReadonly();
  readonly accessToken = this.accessTokenState.asReadonly();
  readonly isAuthenticated = computed(
    () => this.userState() !== null && this.accessTokenState() !== null,
  );

  login(request: LoginRequest): Observable<AuthenticatedUser> {
    return this.http.post<LoginResponse>('/api/v1/auth/login', request).pipe(
      tap((response) => this.applySession(response)),
      map((response) => response.user),
    );
  }

  /**
   * Restores or rotates the session using the HttpOnly refresh cookie. Concurrent callers share one
   * in-flight request so refresh token rotation cannot race with itself.
   */
  refreshSession(): Observable<LoginResponse> {
    if (this.refreshRequest$ !== null) {
      return this.refreshRequest$;
    }

    this.refreshRequest$ = this.http.post<LoginResponse>('/api/v1/auth/refresh', null).pipe(
      tap({
        next: (response) => this.applySession(response),
        error: () => this.clearSession(),
      }),
      finalize(() => {
        this.refreshRequest$ = null;
      }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );

    return this.refreshRequest$;
  }

  loadCurrentUser(): Observable<AuthenticatedUser> {
    return this.http
      .get<AuthenticatedUser>('/api/v1/auth/me')
      .pipe(tap((user) => this.userState.set(user)));
  }

  logout(): Observable<void> {
    return this.http.post<void>('/api/v1/auth/logout', null).pipe(tap(() => this.clearSession()));
  }

  forgotPassword(request: ForgotPasswordRequest): Observable<ForgotPasswordResponse> {
    return this.http.post<ForgotPasswordResponse>('/api/v1/auth/forgot-password', request);
  }

  resetPassword(request: ResetPasswordRequest): Observable<void> {
    return this.http.post<void>('/api/v1/auth/reset-password', request);
  }

  clearSession(): void {
    this.accessTokenState.set(null);
    this.userState.set(null);
  }

  private applySession(response: LoginResponse): void {
    this.accessTokenState.set(response.accessToken);
    this.userState.set(response.user);
  }
}
