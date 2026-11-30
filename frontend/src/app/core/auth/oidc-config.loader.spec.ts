import { AuthConfig } from '../api/models';
import { buildOidcConfig, providersOf } from './oidc-config.loader';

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
      customParamsAuthRequest: {},
    });
    expect(dev).toMatchObject({ configId: 'dev', useRefreshToken: true, customParamsAuthRequest: { resource: 'mcp-store-api' } });
  });
});
