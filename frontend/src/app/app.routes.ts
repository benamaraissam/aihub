import { Routes } from '@angular/router';
import { adminGuard, authGuard } from './core/auth/auth.guards';

export const routes: Routes = [
  // Public authentication routes (rendered full screen, without the app shell).
  {
    path: 'login',
    title: 'Sign in',
    loadComponent: () => import('./features/auth/login.page').then((m) => m.LoginPage),
  },
  { path: 'sign-in', redirectTo: 'login' },
  {
    path: 'auth/callback/:provider',
    title: 'Signing in',
    loadComponent: () => import('./features/auth/callback.page').then((m) => m.CallbackPage),
  },
  {
    path: 'auth/callback',
    title: 'Signing in',
    loadComponent: () => import('./features/auth/callback.page').then((m) => m.CallbackPage),
  },
  {
    path: 'logout',
    title: 'Signing out',
    loadComponent: () => import('./features/auth/logout.page').then((m) => m.LogoutPage),
  },

  // Everything else requires a session (Agentic behaviour) and renders inside the app shell (sidebar + header).
  {
    path: '',
    loadComponent: () => import('./layout/app-shell/app-shell.component').then((m) => m.AppShellComponent),
    canActivateChild: [authGuard],
    children: [
      {
        path: '',
        title: 'Home',
        loadComponent: () => import('./features/home/home.page').then((m) => m.HomePage),
      },
      {
        path: 'servers',
        title: 'Servers',
        loadComponent: () => import('./features/servers/servers.page').then((m) => m.ServersPage),
      },
      {
        path: 'servers/:slug',
        title: 'Server',
        loadComponent: () =>
          import('./features/servers/server-detail.page').then((m) => m.ServerDetailPage),
      },
      {
        path: 'connections/callback',
        title: 'Connecting your account',
        loadComponent: () =>
          import('./features/servers/connection-callback.page').then((m) => m.ConnectionCallbackPage),
      },
      {
        path: 'skills',
        title: 'Skills',
        loadComponent: () => import('./features/skills/skills.page').then((m) => m.SkillsPage),
      },
      {
        path: 'skills/:name',
        title: 'Skill',
        loadComponent: () =>
          import('./features/skills/skill-detail.page').then((m) => m.SkillDetailPage),
      },
      {
        path: 'connect',
        title: 'Connect',
        loadComponent: () => import('./features/connect/connect.page').then((m) => m.ConnectPage),
      },
      {
        path: 'publish/server',
        title: 'Publish a server',
        canActivate: [authGuard],
        loadComponent: () =>
          import('./features/publish/publish-server.page').then((m) => m.PublishServerPage),
      },
      {
        path: 'publish/skill',
        title: 'Publish a skill',
        canActivate: [authGuard],
        loadComponent: () =>
          import('./features/publish/publish-skill.page').then((m) => m.PublishSkillPage),
      },
      {
        path: 'dashboard',
        title: 'Dashboard',
        canActivate: [authGuard],
        loadComponent: () =>
          import('./features/dashboard/dashboard.page').then((m) => m.DashboardPage),
      },
      {
        path: 'admin',
        title: 'Administration',
        canActivate: [adminGuard],
        loadComponent: () => import('./features/admin/admin.page').then((m) => m.AdminPage),
      },
      {
        path: 'forbidden',
        title: 'Access denied',
        loadComponent: () =>
          import('./features/errors/forbidden.page').then((m) => m.ForbiddenPage),
      },
      {
        path: '**',
        title: 'Not found',
        loadComponent: () => import('./features/errors/not-found.page').then((m) => m.NotFoundPage),
      },
    ],
  },
];
