import { inject } from '@angular/core';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree } from '@angular/router';
import { AuthService } from './auth.service';

/**
 * Requires a signed-in user (Agentic behaviour: the whole app sits behind the login page). Used as `canActivate` and
 * `canActivateChild`; the login page returns to `returnUrl` afterwards.
 */
export const authGuard = (_route: ActivatedRouteSnapshot, state: RouterStateSnapshot): boolean | UrlTree => {
  const auth = inject(AuthService);
  if (auth.isAuthenticated()) {
    return true;
  }
  return inject(Router).createUrlTree(['/login'], { queryParams: state.url && state.url !== '/' ? { returnUrl: state.url } : {} });
};

/** Requires `is_admin` from `GET /api/auth/me`. */
export const adminGuard = async (_route: ActivatedRouteSnapshot, state: RouterStateSnapshot): Promise<boolean | UrlTree> => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (!auth.isAuthenticated()) {
    return router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
  }
  const me = await auth.ensureMe();
  return me?.is_admin ? true : router.createUrlTree(['/forbidden']);
};
