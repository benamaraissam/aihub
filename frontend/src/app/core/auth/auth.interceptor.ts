import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { AppConfigService } from '../config/app-config.service';
import { AuthStore } from './auth.store';
import { providersOf } from './oidc-config.loader';

/** True for URLs served by an identity provider (discovery, JWKS, token endpoint, ...). */
function isIdentityProviderUrl(url: string, issuers: readonly string[]): boolean {
  const target = new URL(url, window.location.origin).href;
  if (/\/\.well-known\//.test(target)) {
    return true;
  }
  return issuers.some((issuer) => {
    const base = issuer.replace(/\/+$/, '');
    return target === base || target.startsWith(`${base}/`);
  });
}

/**
 * Attaches `Authorization: Bearer <access token>` to calls to the MCP Store API only — never to
 * third-party hosts, nor to any identity provider's own endpoints.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const store = inject(AuthStore);
  const config = inject(AppConfigService);
  const token = store.accessToken();
  if (!token || req.headers.has('Authorization') || !config.isApiUrl(req.url) || isIdentityProviderUrl(req.url, providersOf(store.config()).map((p) => p.authority))) {
    return next(req);
  }
  return next(req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }));
};
