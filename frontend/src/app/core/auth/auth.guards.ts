import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

/** Requires a signed-in user; otherwise shows the "Sign in required" page (which returns here afterwards). */
export const authGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  if (auth.isAuthenticated()) {
    return true;
  }
  return inject(Router).createUrlTree(['/sign-in'], { queryParams: { returnTo: state.url } });
};

/** Requires `is_admin` from `GET /api/auth/me`. */
export const adminGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (!auth.isAuthenticated()) {
    return router.createUrlTree(['/sign-in'], { queryParams: { returnTo: state.url } });
  }
  const me = await auth.ensureMe();
  return me?.is_admin ? true : router.createUrlTree(['/forbidden']);
};
