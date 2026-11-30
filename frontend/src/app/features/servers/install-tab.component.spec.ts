import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { API, GATEWAY_URL, TIME_CONFIGS } from '../../../testing/fixtures';
import { AppConfigService } from '../../core/config/app-config.service';
import { InstallTabComponent } from './install-tab.component';

describe('InstallTabComponent', () => {
  let fixture: ComponentFixture<InstallTabComponent>;
  let http: HttpTestingController;
  const slug = 'io-github-modelcontextprotocol-time';

  /** Runs effects/change detection and lets async work (router, microtasks) finish. Not `whenStable()`: open HTTP requests keep the app unstable. */
  const settle = async () => {
    TestBed.tick();
    await new Promise((r) => setTimeout(r));
    TestBed.tick();
  };

  beforeEach(async () => {
    TestBed.configureTestingModule({ imports: [InstallTabComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    TestBed.inject(AppConfigService).set({ apiBaseUrl: API });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(InstallTabComponent);
    fixture.componentRef.setInput('slug', slug);
    await settle();
  });

  afterEach(() => http.verify());

  it('leads with the Streamable HTTP URL and per-client snippets', async () => {
    http.expectOne(`${API}/api/servers/${slug}/configs`).flush(TIME_CONFIGS);
    await settle();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="streamable-http-url"]')?.textContent?.trim()).toBe(GATEWAY_URL);
    expect(el.textContent).toContain('runs on the store');
    expect(el.querySelector('[role="tablist"]')).not.toBeNull();
    expect(el.textContent).toContain(`"url": "${GATEWAY_URL}"`);
    expect(el.textContent).toContain('uvx');
  });

  it('shows local-only instructions without an endpoint URL', async () => {
    const { url: _url, ...local } = TIME_CONFIGS;
    http.expectOne(`${API}/api/servers/${slug}/configs`).flush({ ...local, mode: 'local', local_stdio: undefined });
    await settle();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="streamable-http-url"]')).toBeNull();
  });

  it('reports a load failure', async () => {
    http.expectOne(`${API}/api/servers/${slug}/configs`).flush({ detail: 'Server not found' }, { status: 404, statusText: 'Not Found' });
    await settle();
    expect((fixture.nativeElement as HTMLElement).querySelector('[role="alert"]')?.textContent).toContain('Server not found');
  });
});
