import { LogLevel, OpenIdConfiguration, StsConfigHttpLoader, StsConfigLoader } from 'angular-auth-oidc-client';
import { defer, of, throwError } from 'rxjs';
import { AuthConfig } from '../api/models';
import { AuthStore } from './auth.store';

export const CALLBACK_PATH = '/auth/callback';

/** Translates the API's `/api/auth/config` document into an `angular-auth-oidc-client` configuration. */
export function buildOidcConfig(config: AuthConfig, origin: string): OpenIdConfiguration {
  const scopes = config.scopes.split(/\s+/).filter(Boolean);
  const refreshTokens = scopes.includes('offline_access');
  return {
    authority: config.issuer.replace(/\/+$/, ''),
    clientId: config.client_id,
    redirectUrl: `${origin}${CALLBACK_PATH}`,
    postLogoutRedirectUri: `${origin}/`,
    scope: scopes.join(' '),
    responseType: 'code',
    // Silent renew with refresh tokens (no iframe); only possible when the provider grants offline_access.
    silentRenew: refreshTokens,
    useRefreshToken: refreshTokens,
    renewTimeBeforeTokenExpiresInSeconds: 30,
    ignoreNonceAfterRefresh: true,
    // We navigate ourselves after the callback (see CallbackComponent).
    triggerAuthorizationResultEvent: true,
    autoUserInfo: false,
    startCheckSession: false,
    historyCleanupOff: false,
    // RFC 8707 resource indicator for the dev IdP (providers that do not support it ignore it).
    customParamsAuthRequest: config.mode === 'dev' && config.audience ? { resource: config.audience } : {},
    logLevel: LogLevel.Warn,
  };
}

/** `StsConfigLoader` reading the configuration fetched during app initialisation. */
export function oidcConfigLoaderFactory(store: AuthStore): StsConfigLoader {
  return new StsConfigHttpLoader(
    defer(() => {
      const config = store.config();
      return config ? of(buildOidcConfig(config, window.location.origin)) : throwError(() => new Error('Auth configuration not loaded'));
    }),
  );
}
