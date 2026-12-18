import { Routes } from '@angular/router';
import { adminGuard, authGuard, guestGuard } from './guards/auth.guard';

export const routes: Routes = [
  { path: '', redirectTo: 'overview', pathMatch: 'full' },
  {
    path: 'login',
    canActivate: [guestGuard],
    loadComponent: () =>
      import('./pages/login/login.component').then((m) => m.LoginComponent),
    title: 'Sign in — SRM Trichy ANPR Gate Security',
  },
  {
    path: 'overview',
    canActivate: [authGuard, adminGuard],
    loadComponent: () =>
      import('./pages/overview/overview.component').then((m) => m.OverviewComponent),
    title: 'Overview — SRM Trichy ANPR Gate Security',
  },
  {
    path: 'live-monitoring',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./pages/live-monitoring/live-monitoring.component').then(
        (m) => m.LiveMonitoringComponent
      ),
    title: 'Live Gate Monitoring — SRM Trichy ANPR Gate Security',
  },
  {
    path: 'vehicle-management',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./pages/vehicle-management/vehicle-management.component').then(
        (m) => m.VehicleManagementComponent
      ),
    title: 'Vehicles Inside — SRM Trichy ANPR Gate Security',
  },
  {
    path: 'access-logs',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./pages/access-logs/access-logs.component').then((m) => m.AccessLogsComponent),
    title: 'Entry / Exit History — SRM Trichy ANPR Gate Security',
  },
  {
    path: 'alerts',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./pages/alerts/alerts.component').then((m) => m.AlertsComponent),
    title: 'Unclear Plates — SRM Trichy ANPR Gate Security',
  },
  {
    path: 'gates',
    canActivate: [authGuard, adminGuard],
    loadComponent: () =>
      import('./pages/gates/gates.component').then((m) => m.GatesComponent),
    title: 'Gates — SRM Trichy ANPR Gate Security',
  },
  {
    path: 'cameras',
    canActivate: [authGuard, adminGuard],
    loadComponent: () =>
      import('./pages/camera-management/camera-management.component').then(
        (m) => m.CameraManagementComponent
      ),
    title: 'Camera Management — SRM Trichy ANPR Gate Security',
  },
  {
    path: 'settings',
    canActivate: [authGuard, adminGuard],
    loadComponent: () =>
      import('./pages/settings/settings.component').then((m) => m.SettingsComponent),
    title: 'Settings & Administration — SRM Trichy ANPR Gate Security',
  },
  { path: '**', redirectTo: 'overview' },
];
