import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API } from '../../../testing/fixtures';
import { AppConfigService } from '../config/app-config.service';
import { authInterceptor } from './auth.interceptor';
import { AuthStore } from './auth.store';

describe('authInterceptor', () => {
  let http: HttpClient;
  let ctrl: HttpTestingController;
  let store: AuthStore;
  let config: AppConfigService;

  const authHeader = (url: string, headers?: Record<string, string>): string | null => {
    http.get(url, { headers }).subscribe();
    const req = ctrl.expectOne(url);
    req.flush({});
    return req.request.headers.get('Authorization');
  };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting()] });
    http = TestBed.inject(HttpClient);
    ctrl = TestBed.inject(HttpTestingController);
    store = TestBed.inject(AuthStore);
    config = TestBed.inject(AppConfigService);
    config.set({ apiBaseUrl: API });
    store.accessToken.set('tok-123');
    store.config.set({ mode: 'dev', issuer: `${API}/dev-idp`, client_id: 'mcp-store-web', scopes: 'openid', audience: null });
  });

  afterEach(() => ctrl.verify());

  it('adds the bearer token to API calls', () => {
    expect(authHeader(`${API}/api/servers`)).toBe('Bearer tok-123');
    expect(authHeader(`${API}/api/auth/me`)).toBe('Bearer tok-123');
  });

  it('never sends the token to third-party hosts', () => {
    expect(authHeader('https://registry.example.test/v0/servers')).toBeNull();
    expect(authHeader('http://127.0.0.1:5081/api/servers')).toBeNull();
  });

  it('never sends the token to the identity provider, even on the API origin', () => {
    expect(authHeader(`${API}/dev-idp/token`)).toBeNull();
    expect(authHeader(`${API}/.well-known/openid-configuration`)).toBeNull();
  });

  it('never sends the token to any configured provider', () => {
    store.config.set({
      mode: 'oidc',
      issuer: 'https://login.microsoftonline.com/t/v2.0',
      client_id: 'spa',
      scopes: 'openid',
      audience: null,
      providers: [
        { name: 'azuread', type: 'azuread', display_name: 'Microsoft', issuer: 'https://login.microsoftonline.com/t/v2.0', client_id: 'spa', scopes: 'openid', audience: null },
        { name: 'dev', type: 'dev', display_name: 'Dev', issuer: `${API}/dev-idp`, client_id: 'mcp-store-web', scopes: 'openid', audience: null },
      ],
    });
    expect(authHeader(`${API}/dev-idp/userinfo`)).toBeNull();
    expect(authHeader(`${API}/api/servers`)).toBe('Bearer tok-123');
  });

  it('does nothing when signed out and keeps an explicit Authorization header', () => {
    expect(authHeader(`${API}/api/servers`, { Authorization: 'Bearer pat' })).toBe('Bearer pat');
    store.accessToken.set(null);
    expect(authHeader(`${API}/api/servers`)).toBeNull();
  });

  it('treats relative URLs as API calls when the API is same-origin', () => {
    config.set({ apiBaseUrl: '' });
    expect(authHeader('/api/servers')).toBe('Bearer tok-123');
    expect(authHeader(`${API}/api/servers`)).toBeNull();
  });
});
