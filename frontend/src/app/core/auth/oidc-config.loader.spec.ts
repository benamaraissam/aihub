import { AuthConfig, AuthProvider } from '../api/models';
import { buildOidcConfig, callbackProvider, isPublicAuthPath, providerForCallback, providersOf, redirectUriOf } from './oidc-config.loader';

const legacy: AuthConfig = { mode: 'dev', issuer: 'http://127.0.0.1:5080/dev-idp', client_id: 'mcp-store-web', scopes: 'openid mcp-store-api offline_access', audience: 'mcp-store-api' };

describe('oidc config loader', () => {
  it('falls back to the top-level provider of older APIs', () => {
    expect(providersOf(null)).toEqual([]);
    const [dev] = providersOf(legacy);
    expect(dev).toMatchObject({ name: 'dev', type: 'dev', issuer: legacy.issuer, client_id: 'mcp-store-web' });
  });

  it('builds one OIDC configuration per provider with a shared callback', () => {
    const config: AuthConfig = {
      ...legacy,
      providers: [
        { name: 'azuread', type: 'azuread', display_name: 'Microsoft', issuer: 'https://login.microsoftonline.com/t/v2.0/', client_id: 'spa-app', scopes: 'openid profile api://mcp-store/access_as_user', audience: 'api://mcp-store' },
        { name: 'dev', type: 'dev', display_name: 'Development account', issuer: legacy.issuer, client_id: 'mcp-store-web', scopes: legacy.scopes, audience: 'mcp-store-api' },
      ],
    };
    const [azure, dev] = providersOf(config).map((p) => buildOidcConfig(p, 'http://127.0.0.1:4200'));
    expect(azure).toMatchObject({
      configId: 'azuread',
      authority: 'https://login.microsoftonline.com/t/v2.0',
      clientId: 'spa-app',
      redirectUrl: 'http://127.0.0.1:4200/auth/callback/azuread',
      useRefreshToken: false,
      silentRenew: false,
      disableIdTokenValidation: true,
      customParamsAuthRequest: {},
    });
    expect(dev).toMatchObject({ configId: 'dev', redirectUrl: 'http://127.0.0.1:4200/auth/callback/dev', customParamsAuthRequest: { resource: 'mcp-store-api' } });
  });

  it('recognises public auth routes and the provider of a callback', () => {
    expect(callbackProvider('/auth/callback/azuread')).toBe('azuread');
    expect(callbackProvider('/auth/callback')).toBeNull();
    expect(isPublicAuthPath('/login?returnUrl=%2Fadmin')).toBe(true);
    expect(isPublicAuthPath('/auth/callback/duende')).toBe(true);
    expect(isPublicAuthPath('/logout')).toBe(true);
    expect(isPublicAuthPath('/loginx')).toBe(false);
    expect(isPublicAuthPath('/admin')).toBe(false);
  });

  it('uses the registered redirect URI verbatim and maps its callback back to the provider', () => {
    const base = { type: 'azuread' as const, display_name: 'Microsoft', issuer: 'https://login.microsoftonline.com/t/v2.0', client_id: 'spa-app', scopes: 'openid', audience: null };
    const azure: AuthProvider = { ...base, name: 'azuread', redirect_uri: 'http://localhost:4200/auth/callback/AzureAd' };
    const relative: AuthProvider = { ...base, name: 'corp', redirect_uri: '/auth/callback/Corp' };
    const plain: AuthProvider = { ...base, name: 'duende', redirect_uri: null };

    expect(redirectUriOf(azure, 'http://127.0.0.1:4200')).toBe('http://localhost:4200/auth/callback/AzureAd');
    expect(buildOidcConfig(azure, 'http://localhost:4200').redirectUrl).toBe('http://localhost:4200/auth/callback/AzureAd');
    expect(redirectUriOf(relative, 'http://127.0.0.1:4200')).toBe('http://127.0.0.1:4200/auth/callback/Corp');
    expect(redirectUriOf(plain, 'http://127.0.0.1:4200')).toBe('http://127.0.0.1:4200/auth/callback/duende');

    const providers = [azure, relative, plain];
    expect(providerForCallback(providers, '/auth/callback/AzureAd')?.name).toBe('azuread');
    expect(providerForCallback(providers, '/auth/callback/corp')?.name).toBe('corp');
    expect(providerForCallback(providers, '/auth/callback/duende')?.name).toBe('duende');
    expect(providerForCallback(providers, '/auth/callback/unknown')).toBeNull();
  });
});
