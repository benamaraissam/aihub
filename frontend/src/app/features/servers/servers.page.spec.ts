import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { API, page, server } from '../../../testing/fixtures';
import { AppConfigService } from '../../core/config/app-config.service';
import { SERVER_PAGE_SIZE, ServersPage } from './servers.page';

describe('ServersPage', () => {
  let harness: RouterTestingHarness;
  let http: HttpTestingController;
  let router: Router;

  /** Runs effects/change detection and lets async work (router, microtasks) finish. Not `whenStable()`: open HTTP requests keep the app unstable. */
  const settle = async () => {
    TestBed.tick();
    await new Promise((r) => setTimeout(r));
    TestBed.tick();
  };

  const expectList = (): TestRequest => http.expectOne((r) => r.url === `${API}/api/servers`);

  const flushLookups = () => {
    http.expectOne(`${API}/api/categories`).flush([{ id: 'c1', slug: 'utilities', name: 'Utilities', description: null, icon: null, server_count: 3, skill_count: 0 }]);
    http.expectOne(`${API}/api/tags`).flush([{ tag: 'time', count: 2 }]);
  };

  const query = () => router.parseUrl(router.url).queryParams;

  const button = (name: string): HTMLButtonElement => {
    const match = Array.from((harness.routeNativeElement as HTMLElement).querySelectorAll('button')).find((b) => b.textContent?.trim().startsWith(name));
    if (!match) throw new Error(`No button "${name}"`);
    return match;
  };

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'servers', component: ServersPage }, { path: 'servers/:slug', children: [] }], withComponentInputBinding()), provideHttpClient(), provideHttpClientTesting()],
    });
    TestBed.inject(AppConfigService).set({ apiBaseUrl: API });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    harness = await RouterTestingHarness.create();
  });

  afterEach(() => http.verify());

  it('maps the query string to API filters and renders the results', async () => {
    await harness.navigateByUrl('/servers?q=time&auth=oauth2&tag=time&page=2');
    await settle();
    const req = expectList();
    expect(req.request.params.get('q')).toBe('time');
    expect(req.request.params.get('auth')).toBe('oauth2');
    expect(req.request.params.get('tag')).toBe('time');
    expect(req.request.params.get('page')).toBe('2');
    expect(req.request.params.get('page_size')).toBe(String(SERVER_PAGE_SIZE));
    expect(req.request.params.get('sort')).toBe('popular');
    expect(req.request.params.has('transport')).toBe(false);
    req.flush(page([server()], 30, 2));
    flushLookups();
    await settle();

    const el = harness.routeNativeElement as HTMLElement;
    expect(el.textContent).toContain('Time & Timezones');
    expect(el.querySelector('[data-testid="results-count"]')?.textContent).toContain('30 results');
    expect(el.querySelector('[data-testid="active-filters"]')?.textContent).toContain('auth:oauth2');
    expect(el.textContent).toContain('Page 2 of 2');
  });

  it('applies a filter by updating the URL and resetting pagination', async () => {
    await harness.navigateByUrl('/servers?auth=oauth2&page=2');
    await settle();
    expectList().flush(page([server()], 30, 2));
    flushLookups();
    await settle();

    button('Streamable HTTP').click();
    await settle();
    expect(query()).toEqual({ auth: 'oauth2', transport: 'streamable-http' });
    const req = expectList();
    expect(req.request.params.get('transport')).toBe('streamable-http');
    expect(req.request.params.get('page')).toBe('1');
    req.flush(page([server()], 1));
    await settle();
  });

  it('pages forward while keeping filters, and clears everything', async () => {
    await harness.navigateByUrl('/servers?transport=stdio');
    await settle();
    expectList().flush(page([server()], 50, 1));
    flushLookups();
    await settle();

    button('Next').click();
    await settle();
    expect(query()).toEqual({ transport: 'stdio', page: '2' });
    expectList().flush(page([server({ id: 's2', title: 'Second page' })], 50, 2));
    await settle();
    expect((harness.routeNativeElement as HTMLElement).textContent).toContain('Second page');

    button('Clear all').click();
    await settle();
    expect(query()).toEqual({});
    expectList().flush(page([], 0));
    await settle();
    expect((harness.routeNativeElement as HTMLElement).textContent).toContain('No servers match');
  });

  it('shows an error with retry when the API fails', async () => {
    await harness.navigateByUrl('/servers');
    await settle();
    expectList().flush({ title: 'Boom', detail: 'Database unavailable' }, { status: 503, statusText: 'Service Unavailable' });
    flushLookups();
    await settle();
    const el = harness.routeNativeElement as HTMLElement;
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Database unavailable');
    button('Try again').click();
    await settle();
    expectList().flush(page([server()], 1));
    await settle();
    expect(el.textContent).toContain('Time & Timezones');
  });
});
