import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { API } from '../../../testing/fixtures';
import { OAuthClient } from '../../core/api/models';
import { AppConfigService } from '../../core/config/app-config.service';
import { OAuthClientsPanelComponent, parseRedirectUris } from './oauth-clients-panel.component';

const client = (over: Partial<OAuthClient>): OAuthClient => ({
  id: 'id-1',
  client_id: 'mcpc_abc',
  name: 'Visual Studio Code',
  kind: 'dynamic',
  status: 'active',
  redirect_uris: ['http://127.0.0.1/'],
  confidential: false,
  client_uri: null,
  logo_uri: null,
  software_id: null,
  software_version: null,
  created_at: '2026-12-01T10:00:00Z',
  last_used_at: null,
  active_grants: 2,
  ...over,
});

describe('parseRedirectUris', () => {
  it('splits lines, spaces and commas and drops duplicates', () => {
    expect(parseRedirectUris(' https://a.example/cb\nhttp://127.0.0.1/cb, https://a.example/cb ')).toEqual(['https://a.example/cb', 'http://127.0.0.1/cb']);
    expect(parseRedirectUris('   ')).toEqual([]);
  });
});

describe('OAuthClientsPanelComponent', () => {
  let fixture: ComponentFixture<OAuthClientsPanelComponent>;
  let http: HttpTestingController;
  let el: HTMLElement;

  const settle = async () => {
    TestBed.tick();
    await new Promise((r) => setTimeout(r));
    TestBed.tick();
  };
  const q = <T extends HTMLElement>(selector: string) => {
    const node = el.querySelector<T>(selector);
    if (!node) throw new Error(`${selector} missing`);
    return node;
  };

  beforeEach(async () => {
    TestBed.configureTestingModule({ imports: [OAuthClientsPanelComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    TestBed.inject(AppConfigService).set({ apiBaseUrl: API });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(OAuthClientsPanelComponent);
    el = fixture.nativeElement as HTMLElement;
    await settle();
    http.expectOne(`${API}/api/admin/oauth-clients`).flush([client({ id: 'p1', client_id: 'mcpc_pending', name: 'Partner Agent', status: 'pending', active_grants: 0 }), client({})]);
    await settle();
  });

  afterEach(() => http.verify());

  it('lists clients and approves a pending one', async () => {
    expect(q('[data-testid="pending-count"]').textContent).toContain('1 awaiting approval');
    expect(el.textContent).toContain('Visual Studio Code');
    expect(el.textContent).toContain('2 signed-in users');

    q<HTMLButtonElement>('[data-testid="oauth-client-mcpc_pending"] [data-testid="approve"]').click();
    await settle();
    const req = http.expectOne(`${API}/api/admin/oauth-clients/p1/status`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ status: 'active' });
    req.flush(client({ id: 'p1', status: 'active' }));
    await settle();
    http.expectOne(`${API}/api/admin/oauth-clients`).flush([client({ id: 'p1', status: 'active' })]);
    await settle();
  });

  it('creates a confidential client and shows its secret once', async () => {
    const type = async (selector: string, value: string) => {
      const input = q<HTMLInputElement | HTMLTextAreaElement>(selector);
      input.value = value;
      input.dispatchEvent(new Event('input'));
      await settle();
    };
    expect(q<HTMLButtonElement>('[data-testid="create-client"]').disabled).toBe(true);
    await type('[data-testid="client-name"]', 'Ops bot');
    await type('[data-testid="client-redirects"]', 'https://ops.example/cb');
    const confidential = q<HTMLInputElement>('input[name="confidential"]');
    confidential.checked = true;
    confidential.dispatchEvent(new Event('change'));
    await settle();

    q<HTMLButtonElement>('[data-testid="create-client"]').click();
    await settle();
    const req = http.expectOne(`${API}/api/admin/oauth-clients`);
    expect(req.request.body).toEqual({ name: 'Ops bot', redirect_uris: ['https://ops.example/cb'], confidential: true });
    req.flush({ client: client({ id: 'n1', client_id: 'mcpc_new', name: 'Ops bot', kind: 'manual', confidential: true }), client_secret: 'mcps_secret_xyz' });
    await settle();
    http.expectOne(`${API}/api/admin/oauth-clients`).flush([]);
    await settle();
    expect(q('[data-testid="client-created"]').textContent).toContain('mcps_secret_xyz');
  });
});
