import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { AppConfigService } from '../../core/config/app-config.service';
import { ConnectPage, connectSnippets } from './connect.page';

const API = 'http://127.0.0.1:5080';
const server = (slug: string, title: string) => ({ slug, title, name: `io.contoso.mcp/${slug}`, gateway_url: `${API}/gateway/${slug}/mcp` });

describe('connectSnippets', () => {
  it('points every client at the gateway URL of the server', () => {
    const s = connectSnippets(server('weather', 'Weather'), API);
    expect(s.url).toBe(`${API}/gateway/weather/mcp`);
    expect(s.vscode).toContain(`"url": "${API}/gateway/weather/mcp"`);
    expect(s.claudeCode).toContain(`claude mcp add --transport http weather ${API}/gateway/weather/mcp`);
    expect(s.registry).toContain('io.contoso.mcp%2Fweather');
    expect(JSON.stringify(s)).not.toContain(`${API}/mcp"`);
  });
});

describe('ConnectPage', () => {
  let fixture: ComponentFixture<ConnectPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  const settle = async () => {
    TestBed.tick();
    await new Promise((r) => setTimeout(r));
    TestBed.tick();
  };

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [ConnectPage],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { providers: signal([{ displayName: 'Contoso' }]) } },
      ],
    });
    TestBed.inject(AppConfigService).set({ apiBaseUrl: API });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ConnectPage);
    el = fixture.nativeElement as HTMLElement;
    await settle();
  });

  afterEach(() => http.verify());

  const flush = async (items: ReturnType<typeof server>[]) => {
    http.expectOne((r) => r.url === `${API}/api/servers` && r.params.get('gateway') === 'true').flush({ items, total: items.length, page: 1, page_size: 100 });
    http.expectOne(`${API}/api/marketplace/info`).flush({ name: 'mcp-store', git_http_url: `${API}/marketplace.git`, git_file_uri: 'file:///srv/data/marketplace.git', json_url: `${API}/marketplace.json`, plugins: [] });
    await settle();
  };

  it('lists gateway servers and shows the chosen one, with the marketplace URL only', async () => {
    await flush([server('github', 'GitHub'), server('weather', 'Weather')]);
    expect(el.querySelector('[data-testid="gateway-url"]')?.textContent).toContain(`${API}/gateway/github/mcp`);

    const select = el.querySelector<HTMLSelectElement>('[data-testid="connect-server"]')!;
    select.value = 'weather';
    select.dispatchEvent(new Event('change'));
    await settle();
    expect(el.querySelector('[data-testid="gateway-url"]')?.textContent).toContain(`${API}/gateway/weather/mcp`);

    expect(el.querySelector('[data-testid="marketplace-url"]')?.textContent).toContain(`${API}/marketplace.git`);
    expect(el.textContent).not.toContain('file://');
  });

  it('offers the store skills endpoint, chosen by default when no server is behind the gateway', async () => {
    await flush([]);
    expect(el.querySelector('[data-testid="no-gateway-servers"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="gateway-url"]')?.textContent?.trim()).toBe(`${API}/mcp`);
    expect(el.querySelector('[data-testid="store-endpoint"]')?.textContent).toContain('search_skills');
    expect(el.textContent).toContain(`"mcp-store": {`);
    expect(el.textContent).toContain(`"url": "${API}/mcp"`);
  });

  it('switches from a gateway server to the store skills endpoint', async () => {
    await flush([server('github', 'GitHub')]);
    expect(el.querySelector('[data-testid="store-endpoint"]')).toBeNull();
    const select = el.querySelector<HTMLSelectElement>('[data-testid="connect-server"]')!;
    select.value = '__store__';
    select.dispatchEvent(new Event('change'));
    await settle();
    expect(el.querySelector('[data-testid="gateway-url"]')?.textContent?.trim()).toBe(`${API}/mcp`);
    expect(el.querySelector('[data-testid="store-endpoint"]')).not.toBeNull();
  });
});
