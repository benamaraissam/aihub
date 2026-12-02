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

  const flush = async () => {
    http.expectOne(`${API}/api/marketplace/info`).flush({ name: 'contoso-store', git_http_url: `${API}/marketplace.git`, git_file_uri: 'file:///srv/data/marketplace.git', json_url: `${API}/marketplace.json`, plugins: [] });
    await settle();
  };

  it('explains how to connect the store once: skills endpoint, server URL pattern, marketplace', async () => {
    await flush();
    expect(el.querySelector('[data-testid="store-url"]')?.textContent?.trim()).toBe(`${API}/mcp`);
    expect(el.textContent).toContain(`"contoso-store": {`);
    expect(el.textContent).toContain(`"url": "${API}/mcp"`);
    expect(el.querySelector('[data-testid="vscode-skills"]')?.textContent).toContain('chat.agentHost.mcpSkills.enabled');
    expect(el.querySelector('[data-testid="gateway-pattern"]')?.textContent?.trim()).toBe(`${API}/gateway/<server>/mcp`);
    expect(el.querySelector('[data-testid="connect-server"]')).toBeNull(); // no per-server picker
    expect(el.querySelector('[data-testid="marketplace-url"]')?.textContent).toContain(`${API}/marketplace.git`);
    expect(el.textContent).not.toContain('file://');
  });

  it('switches the endpoint to the saved skills only', async () => {
    await flush();
    el.querySelector<HTMLButtonElement>('[data-testid="skills-saved"]')!.click();
    await settle();
    expect(el.querySelector('[data-testid="store-url"]')?.textContent?.trim()).toBe(`${API}/mcp/saved`);
    expect(el.textContent).toContain(`"url": "${API}/mcp/saved"`);
    expect(el.querySelector('[data-testid="skills-scope-hint"]')?.textContent).toContain('you saved');
  });

  it('explains what the VS Code gallery lists and that it needs https', async () => {
    await flush();
    expect(el.textContent).toContain('"chat.mcp.gallery.enabled": true');
    expect(el.querySelector('[data-testid="gallery-scope"]')?.textContent).toContain('public, approved MCP servers');
    expect(el.querySelector('[data-testid="gallery-https"]')?.textContent).toContain('https://127.0.0.1:5443/vscode');
  });
});
