import { AuthConfig, AuthProvider } from '../api/models';
import { buildOidcConfig, callbackProvider, isPublicAuthPath, providerForCallback, providersOf, redirectUriOf } from './oidc-config.loader';

const DEV = 'http://127.0.0.1:5080/dev-idp';
const provider = (p: Partial<AuthProvider> & Pick<AuthProvider, 'name' | 'kind'>): AuthProvider => ({
  type: 'FrontendOidc',
  authority: 'https://login.microsoftonline.com/t/v2.0',
  clientId: 'spa-app',
  scopes: 'openid',
  displayName: p.name,
  ...p,
});

describe('oidc config loader', () => {
  it('reads the providers of the Agentic schema', () => {
    expect(providersOf(null)).toEqual([]);
    expect(providersOf({ providers: [provider({ name: 'Dev', kind: 'dev', authority: DEV })] }).map((p) => p.name)).toEqual(['Dev']);
  });

  it('builds one OIDC configuration per provider with a shared callback', () => {
    const config: AuthConfig = {
      providers: [
        provider({ name: 'AzureAd', kind: 'azuread', authority: 'https://login.microsoftonline.com/t/v2.0/', scopes: 'openid profile api://mcp-store/access_as_user', tenantId: 't' }),
        provider({ name: 'Dev', kind: 'dev', authority: DEV, clientId: 'mcp-store-web' }),
      ],
    };
    const [azure, dev] = providersOf(config).map((p) => buildOidcConfig(p, 'http://127.0.0.1:4200'));
    expect(azure).toMatchObject({
      configId: 'AzureAd',
      authority: 'https://login.microsoftonline.com/t/v2.0',
      clientId: 'spa-app',
      redirectUrl: 'http://127.0.0.1:4200/auth/callback/AzureAd',
      useRefreshToken: false,
      silentRenew: false,
      disableIdTokenValidation: true,
    });
    expect(dev).toMatchObject({ configId: 'Dev', authority: DEV, clientId: 'mcp-store-web', redirectUrl: 'http://127.0.0.1:4200/auth/callback/Dev' });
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
    const azure = provider({ name: 'azuread', kind: 'azuread', redirectUri: 'http://localhost:4200/auth/callback/AzureAd' });
    const relative = provider({ name: 'corp', kind: 'oidc', redirectUri: '/auth/callback/Corp' });
    const plain = provider({ name: 'duende', kind: 'duende', redirectUri: null });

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
