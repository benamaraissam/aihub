import { LogLevel, OpenIdConfiguration, StsConfigHttpLoader, StsConfigLoader } from 'angular-auth-oidc-client';
import { defer, of, throwError } from 'rxjs';
import { AuthConfig, AuthProvider } from '../api/models';
import { AuthStore } from './auth.store';

/** Prefix of the redirect URIs: each provider returns to `{origin}/auth/callback/{provider}` (Agentic convention). */
export const CALLBACK_PATH = '/auth/callback';

/** Routes rendered full screen, without the app shell and without requiring a session. */
export const PUBLIC_AUTH_PATHS = ['/login', '/sign-in', CALLBACK_PATH, '/logout'];

export function isPublicAuthPath(path: string): boolean {
  const pathname = path.split(/[?#]/)[0];
  return PUBLIC_AUTH_PATHS.some((p) => pathname === p || pathname.startsWith(`${p}/`));
}

/** Provider named by a callback path (`/auth/callback/azuread` → `azuread`), if any. */
export function callbackProvider(pathname: string): string | null {
  const match = /^\/auth\/callback\/([^/?#]+)/.exec(pathname);
  return match ? decodeURIComponent(match[1]) : null;
}

/**
 * Redirect URI sent to the provider. Must match the provider's registration exactly (Entra compares it
 * case-sensitively), so a configured `redirect_uri` is used verbatim; relative values resolve against `origin`.
 */
export function redirectUriOf(provider: AuthProvider, origin: string): string {
  const configured = provider.redirect_uri?.trim();
  if (!configured) {
    return `${origin}${CALLBACK_PATH}/${provider.name}`;
  }
  return /^https?:\/\//i.test(configured) ? configured : `${origin}${configured.startsWith('/') ? '' : '/'}${configured}`;
}

/** Provider whose redirect URI is `pathname` (exact path first, then the callback segment ignoring case). */
export function providerForCallback(providers: AuthProvider[], pathname: string): AuthProvider | null {
  const exact = providers.find((p) => new URL(redirectUriOf(p, 'http://spa.invalid')).pathname === pathname);
  if (exact) {
    return exact;
  }
  const segment = callbackProvider(pathname)?.toLowerCase();
  return segment ? (providers.find((p) => p.name.toLowerCase() === segment) ?? null) : null;
}

/** Providers of an `/api/auth/config` document; older APIs only describe one provider in the top-level fields. */
export function providersOf(config: AuthConfig | null): AuthProvider[] {
  if (!config) {
    return [];
  }
  if (config.providers?.length) {
    return config.providers;
  }
  return [
    {
      name: config.mode === 'dev' ? 'dev' : 'oidc',
      type: config.mode,
      display_name: config.mode === 'dev' ? 'Development account' : 'Single sign-on',
      issuer: config.issuer,
      client_id: config.client_id,
      scopes: config.scopes,
      audience: config.audience,
    },
  ];
}

/** Translates one provider into an `angular-auth-oidc-client` configuration (config id = provider name, own callback). */
export function buildOidcConfig(provider: AuthProvider, origin: string): OpenIdConfiguration {
  const scopes = provider.scopes.split(/\s+/).filter(Boolean);
  return {
    configId: provider.name,
    authority: provider.issuer.replace(/\/+$/, ''),
    clientId: provider.client_id,
    redirectUrl: redirectUriOf(provider, origin),
    postLogoutRedirectUri: `${origin}/login`,
    scope: scopes.join(' '),
    responseType: 'code',
    // The provider tokens are only used once, to open a store session (Agentic behaviour): no renewal.
    silentRenew: false,
    useRefreshToken: false,
    ignoreNonceAfterRefresh: true,
    // The ID token is only handed to `POST /api/auth/{provider}/token`, which validates it (signature from the
    // provider's JWKS, issuer, audience = client id, lifetime) and reports the precise reason when it rejects one.
    // The library's own check fails opaquely with Entra ("token(s) validation failed"), so it is not duplicated here;
    // state + PKCE still protect the redirect.
    disableIdTokenValidation: true,
    triggerAuthorizationResultEvent: true,
    autoUserInfo: false,
    startCheckSession: false,
    historyCleanupOff: false,
    // RFC 8707 resource indicator for the dev IdP (other providers express the API through scopes).
    customParamsAuthRequest: provider.type === 'dev' && provider.audience ? { resource: provider.audience } : {},
    logLevel: LogLevel.Warn,
  };
}

/** `StsConfigLoader` reading the configuration fetched during app initialisation: one config per provider. */
export function oidcConfigLoaderFactory(store: AuthStore): StsConfigLoader {
  return new StsConfigHttpLoader(
    defer(() => {
      const providers = providersOf(store.config());
      return providers.length
        ? of(providers.map((p) => buildOidcConfig(p, window.location.origin)))
        : throwError(() => new Error('Auth configuration not loaded'));
    }),
  );
}
