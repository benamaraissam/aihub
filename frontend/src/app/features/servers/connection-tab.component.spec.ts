import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AppConfigService } from '../../core/config/app-config.service';
import { Connection } from '../../core/api/models';
import { ConnectionTabComponent, autoMethod } from './connection-tab.component';

const API = 'http://127.0.0.1:5080';

const connection = (patch: Partial<Connection> = {}): Connection => ({
  mode: 'oauth_user',
  is_remote: true,
  remote_url: 'https://mcp.contoso.com/mcp',
  header_name: 'Authorization',
  header_prefix: 'Bearer ',
  per_user: false,
  user_method: 'authorization',
  authorization_endpoint: 'https://auth.contoso.com/authorize',
  token_endpoint: 'https://auth.contoso.com/token',
  registration_endpoint: null,
  redirect_uri: `${API}/oauth/upstream/callback`,
  client_registered: false,
  client_id: 'store-client',
  app_client_id: null,
  scopes: 'mcp:tools',
  resource: null,
  has_api_key: false,
  has_client_secret: false,
  proxy_enabled: true,
  proxy_url: `${API}/gateway/weather/mcp`,
  can_configure: true,
  credential: { required: true, connected: false, expires_at: null, account: null },
  ...patch,
});

describe('autoMethod', () => {
  it('picks On-Behalf-Of for Entra ID or no endpoints, else a per-user authorization', () => {
    expect(autoMethod('', '')).toBe('on_behalf_of');
    expect(autoMethod('https://login.microsoftonline.com/t/oauth2/v2.0/authorize', '')).toBe('on_behalf_of');
    expect(autoMethod('https://auth.contoso.com/authorize', 'https://auth.contoso.com/token')).toBe('authorization');
  });
});

describe('ConnectionTabComponent', () => {
  let fixture: ComponentFixture<ConnectionTabComponent>;
  let http: HttpTestingController;
  let el: HTMLElement;

  const settle = async () => {
    TestBed.tick();
    await new Promise((r) => setTimeout(r));
    TestBed.tick();
  };

  const load = async (c: Connection) => {
    http.expectOne(`${API}/api/servers/weather/connection`).flush(c);
    await settle();
  };

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [ConnectionTabComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    TestBed.inject(AppConfigService).set({ apiBaseUrl: API });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ConnectionTabComponent);
    fixture.componentRef.setInput('slug', 'weather');
    el = fixture.nativeElement as HTMLElement;
    await settle();
  });

  afterEach(() => http.verify());

  it('shows the method, the redirect URI and a Connect my account button', async () => {
    await load(connection());
    expect(el.querySelector('[data-testid="user-method-summary"]')?.textContent).toContain('Users: authorization once');
    expect(el.querySelector('[data-testid="connect-account"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="redirect-uri"]')?.textContent).toContain(`${API}/oauth/upstream/callback`);
  });

  it('shows who the server sees once connected, and disconnects', async () => {
    await load(connection({ credential: { required: true, connected: true, expires_at: null, account: 'bob@contoso.com' } }));
    expect(el.querySelector('[data-testid="connected-badge"]')?.textContent).toContain('Connected as bob@contoso.com');
    el.querySelector<HTMLButtonElement>('[data-testid="disconnect-account"]')!.click();
    http.expectOne((r) => r.method === 'DELETE' && r.url === `${API}/api/servers/weather/connection/credential`).flush(connection());
    await settle();
    expect(el.querySelector('[data-testid="connect-account"]')).not.toBeNull();
  });

  it('needs no step from users with On-Behalf-Of', async () => {
    await load(connection({ user_method: 'on_behalf_of', authorization_endpoint: null, token_endpoint: null, client_id: null, credential: { required: false, connected: false, expires_at: null } }));
    expect(el.querySelector('[data-testid="user-method-summary"]')?.textContent).toContain('On-Behalf-Of, no extra step');
    expect(el.querySelector('[data-testid="user-account"]')).toBeNull();
  });
});
