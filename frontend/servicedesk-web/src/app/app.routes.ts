import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    redirectTo: 'auth/login',
  },
  {
    path: 'auth/login',
    title: 'Sign in | ServiceDesk',
    loadComponent: () =>
      import('./features/auth/login-placeholder/login-placeholder').then(
        (module) => module.LoginPlaceholder,
      ),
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
