import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from '../services/auth.service';

/**
 * Protects all authenticated application routes (/overview, /live-monitoring,
 * /vehicle-management, /access-logs, /alerts). Redirects unauthenticated users
 * to /login.
 */
export const authGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);

  if (auth.isAuthenticated()) {
    return true;
  }

  return router.createUrlTree(['/login']);
};

/**
 * Restricts Admin-only routes (/overview, /gates, /cameras, /settings) to ADMIN users.
 * Security users are redirected to their Live Gate landing page.
 */
export const adminGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);

  if (!auth.isAuthenticated()) {
    return router.createUrlTree(['/login']);
  }

  if (auth.isAdmin()) {
    return true;
  }

  return router.createUrlTree(['/live-monitoring']);
};

/**
 * Prevents already-signed-in users from staying on /login and redirects them to their home route.
 */
export const guestGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);

  if (auth.isAuthenticated()) {
    return router.createUrlTree([auth.defaultRoute()]);
  }

  return true;
};
