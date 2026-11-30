import { LogLevel, OpenIdConfiguration, StsConfigHttpLoader, StsConfigLoader } from 'angular-auth-oidc-client';
import { defer, of, throwError } from 'rxjs';
import { AuthConfig, AuthProvider } from '../api/models';
import { AuthStore } from './auth.store';

/** Shared redirect URI of every provider (register `{origin}/auth/callback` at each identity provider). */
export const CALLBACK_PATH = '/auth/callback';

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

/** Translates one provider into an `angular-auth-oidc-client` configuration (config id = provider name). */
export function buildOidcConfig(provider: AuthProvider, origin: string): OpenIdConfiguration {
  const scopes = provider.scopes.split(/\s+/).filter(Boolean);
  const refreshTokens = scopes.includes('offline_access');
  return {
    configId: provider.name,
    authority: provider.issuer.replace(/\/+$/, ''),
    clientId: provider.client_id,
    redirectUrl: `${origin}${CALLBACK_PATH}`,
    postLogoutRedirectUri: `${origin}/`,
    scope: scopes.join(' '),
    responseType: 'code',
    // Silent renew with refresh tokens (no iframe); only possible when the provider grants offline_access.
    silentRenew: refreshTokens,
    useRefreshToken: refreshTokens,
    renewTimeBeforeTokenExpiresInSeconds: 30,
    ignoreNonceAfterRefresh: true,
    // We navigate ourselves after the callback (see CallbackPage).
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
