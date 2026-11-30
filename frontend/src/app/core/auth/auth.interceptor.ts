import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { AppConfigService } from '../config/app-config.service';
import { AuthStore } from './auth.store';

/** True for URLs served by the identity provider (discovery, JWKS, token endpoint, ...). */
function isIdentityProviderUrl(url: string, issuer: string | undefined): boolean {
  const target = new URL(url, window.location.origin).href;
  if (/\/\.well-known\//.test(target)) {
    return true;
  }
  if (!issuer) {
    return false;
  }
  const base = issuer.replace(/\/+$/, '');
  return target === base || target.startsWith(`${base}/`);
}

/**
 * Attaches `Authorization: Bearer <access token>` to calls to the MCP Store API only — never to
 * third-party hosts, nor to the identity provider's own endpoints.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const store = inject(AuthStore);
  const config = inject(AppConfigService);
  const token = store.accessToken();
  if (!token || req.headers.has('Authorization') || !config.isApiUrl(req.url) || isIdentityProviderUrl(req.url, store.config()?.issuer)) {
    return next(req);
  }
  return next(req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }));
};
