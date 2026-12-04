import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { API } from '../../../testing/fixtures';
import { AuthService } from '../../core/auth/auth.service';
import { AppConfigService } from '../../core/config/app-config.service';
import { PublishServerPage, isSecureRemote, suggestServerName } from './publish-server.page';

describe('suggestServerName', () => {
  it('builds io.<organization>.mcp/<title> from the store namespace and the title', () => {
    expect(suggestServerName('io.contoso.mcp', 'Weather Now!')).toBe('io.contoso.mcp/weather-now');
    expect(suggestServerName(null, 'Time')).toBe('io.my-organization.mcp/time');
    expect(suggestServerName('io.contoso.mcp', '  ')).toBe('');
  });
});

describe('isSecureRemote', () => {
  it('accepts https anywhere and http only on this machine', () => {
    expect(isSecureRemote('https://mcp.example.com/mcp')).toBe(true);
    expect(isSecureRemote('http://127.0.0.1:5090/mcp')).toBe(true);
    expect(isSecureRemote('http://localhost:5090/mcp')).toBe(true);
    expect(isSecureRemote('http://[::1]:5090/mcp')).toBe(true);
    expect(isSecureRemote('http://mcp.example.com/mcp')).toBe(false);
    expect(isSecureRemote('http://127.0.0.1.evil.example/mcp')).toBe(false);
    expect(isSecureRemote('http://localhost.evil.example/mcp')).toBe(false);
    expect(isSecureRemote('ftp://127.0.0.1/mcp')).toBe(false);
    expect(isSecureRemote('')).toBe(false);
  });
});

describe('PublishServerPage', () => {
  let fixture: ComponentFixture<PublishServerPage>;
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
  const type = async (selector: string, value: string) => {
    const input = q<HTMLInputElement | HTMLTextAreaElement>(selector);
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  };
  const continueButton = () => [...el.querySelectorAll<HTMLButtonElement>('footer button')].find((b) => b.textContent?.includes('Continue'));

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [PublishServerPage],
      providers: [provideRouter([{ path: '**', children: [] }]), provideHttpClient(), provideHttpClientTesting(), { provide: AuthService, useValue: { me: signal({ username: 'alice' }) } }],
    });
    TestBed.inject(AppConfigService).set({ apiBaseUrl: API });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(PublishServerPage);
    el = fixture.nativeElement as HTMLElement;
    await settle();
    http.expectOne(`${API}/api/categories`).flush([]);
    http.expectOne(`${API}/api/store`).flush({ app_name: 'MCP Store', organization: 'contoso', server_namespace: 'io.contoso.mcp' });
    await settle();
  });

  afterEach(() => http.verify());

  it('starts with the connection kind and blocks later steps until it is valid', async () => {
    expect(q('[data-testid="kind-remote"]').getAttribute('aria-checked')).toBe('true');
    expect(continueButton()?.disabled).toBe(true);
    expect(q('[data-testid="step-errors"]').textContent).toContain('Endpoint URL');
    expect(q<HTMLButtonElement>('[data-testid="step-1"]').disabled).toBe(true);

    await type('#ps-remote', 'https://mcp.example.com/mcp');
    expect(continueButton()?.disabled).toBe(false);
    expect(q<HTMLButtonElement>('[data-testid="step-1"]').disabled).toBe(false);
  });

  it('switches to a package and asks for its identifier', async () => {
    q('[data-testid="kind-package"]').click();
    await settle();
    expect(el.querySelector('#ps-remote')).toBeNull();
    expect(q('[data-testid="registry-npm"]').getAttribute('aria-pressed')).toBe('true');
    expect(q('[data-testid="step-errors"]').textContent).toContain('Package');
  });

  it('fills the registry name from the title until the user edits it', async () => {
    await type('#ps-remote', 'https://mcp.example.com/mcp');
    continueButton()?.click();
    await settle();

    await type('#ps-title', 'Weather Now');
    expect(q<HTMLInputElement>('#ps-name').value).toBe('io.contoso.mcp/weather-now');

    await type('#ps-name', 'io.github.acme/weather');
    await type('#ps-title', 'Weather');
    expect(q<HTMLInputElement>('#ps-name').value).toBe('io.github.acme/weather');
  });

  it('submits a remote server from the review step', async () => {
    await type('#ps-remote', 'https://mcp.example.com/mcp');
    continueButton()?.click();
    await settle();
    await type('#ps-title', 'Weather');
    await type('#ps-summary', 'Forecasts for any city in the world.');
    continueButton()?.click();
    await settle();
    continueButton()?.click();
    await settle();

    expect(el.textContent).toContain('https://mcp.example.com/mcp');
    expect(el.textContent).toContain('Authentication tab after publishing');
    [...el.querySelectorAll<HTMLButtonElement>('footer button')].find((b) => b.textContent?.includes('Submit'))?.click();
    await settle();

    const req = http.expectOne(`${API}/api/servers`);
    expect(req.request.body).toMatchObject({
      name: 'io.contoso.mcp/weather',
      initial_version: { registry_type: 'remote', transport: 'streamable-http', remote_url: 'https://mcp.example.com/mcp', package_identifier: null, tools: [] },
    });
    expect(req.request.body).not.toHaveProperty('auth_type');
    req.flush({ slug: 'io-contoso-mcp-weather', status: 'pending' });
    await settle();
  });
});
