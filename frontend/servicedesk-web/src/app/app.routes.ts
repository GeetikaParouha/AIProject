import { Routes } from '@angular/router';
import { authGuard, guestGuard } from './core/auth/auth.guards';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    redirectTo: 'auth/login',
  },
  {
    path: 'auth/login',
    title: 'Sign in | ServiceDesk',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/auth/login/login').then((module) => module.Login),
  },
  {
    path: 'auth/forgot-password',
    title: 'Forgot password | ServiceDesk',
    canActivate: [guestGuard],
    loadComponent: () =>
      import('./features/auth/forgot-password/forgot-password').then(
        (module) => module.ForgotPassword,
      ),
  },
  {
    path: 'auth/reset-password',
    title: 'Reset password | ServiceDesk',
    canActivate: [guestGuard],
    loadComponent: () =>
      import('./features/auth/reset-password/reset-password').then(
        (module) => module.ResetPassword,
      ),
  },
  {
    path: 'workspace',
    title: 'Workspace | ServiceDesk',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./features/workspace/workspace').then((module) => module.Workspace),
  },
  {
    path: 'not-found',
    title: 'Page not found | ServiceDesk',
    loadComponent: () => import('./features/not-found/not-found').then((module) => module.NotFound),
  },
  {
    path: '**',
    redirectTo: 'not-found',
  },
];
