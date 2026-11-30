import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { API, page, server } from '../../../testing/fixtures';
import { AppConfigService } from '../config/app-config.service';
import { ApiError } from './api-error';
import { ApiService, toParams } from './api.service';

describe('ApiService', () => {
  let api: ApiService;
  let http: HttpTestingController;
  let config: AppConfigService;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    config = TestBed.inject(AppConfigService);
    config.set({ apiBaseUrl: `${API}/` });
    api = TestBed.inject(ApiService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('builds list URLs against the configured base and drops empty filters', async () => {
    const result = firstValueFrom(api.listServers({ q: 'time', category: '', tag: undefined, sort: 'popular', page: 2, page_size: 24 }));
    const req = http.expectOne((r) => r.url === `${API}/api/servers`);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.keys().sort()).toEqual(['page', 'page_size', 'q', 'sort']);
    expect(req.request.params.get('page')).toBe('2');
    req.flush(page([server()], 1, 2));
    expect((await result).items[0]?.slug).toBe('io-github-modelcontextprotocol-time');
  });

  it('uses relative URLs when the API base is empty (same origin)', () => {
    config.set({ apiBaseUrl: '' });
    api.server('a/b').subscribe();
    http.expectOne('/api/servers/a%2Fb').flush(server());
  });

  it('maps problem+json failures to ApiError', async () => {
    const result = firstValueFrom(api.validateSkill({ version: '1.0.0', files: [], tags: [] }));
    const req = http.expectOne(`${API}/api/skills/validate`);
    expect(req.request.method).toBe('POST');
    req.flush({ title: 'Invalid skill', detail: 'SKILL.md is required' }, { status: 422, statusText: 'Unprocessable Entity' });
    await expect(result).rejects.toBeInstanceOf(ApiError);
    await expect(result).rejects.toMatchObject({ status: 422, message: 'SKILL.md is required' });
  });

  it('sends multipart uploads with only the non-empty optional fields', () => {
    const file = new File(['zip'], 'my-skill.zip', { type: 'application/zip' });
    api.uploadSkill({ file, fileName: file.name, version: '1.0.0', changelog: '', tags: 'a, b', category_slug: '', repository_url: '' }).subscribe();
    const req = http.expectOne(`${API}/api/skills/upload`);
    const body = req.request.body as FormData;
    expect(body.get('version')).toBe('1.0.0');
    expect(body.get('tags')).toBe('a, b');
    expect(body.has('changelog')).toBe(false);
    expect(body.get('file')).toBeInstanceOf(File);
    req.flush({});
  });

  it('PUTs the gateway configuration', () => {
    api.configureGateway('s1', { enabled: true, env: { API_KEY: 'x' }, remove_env: [] }).subscribe();
    const req = http.expectOne(`${API}/api/admin/servers/s1/gateway`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ enabled: true, env: { API_KEY: 'x' }, remove_env: [] });
    req.flush({ enabled: true, url: null, env_keys: ['API_KEY'], running: false, error: null, tools: [] });
  });
});

describe('toParams', () => {
  it('keeps zero and false but drops null, undefined and empty strings', () => {
    const p = toParams({ a: 0, b: false, c: null, d: undefined, e: '' });
    expect(p.keys()).toEqual(['a', 'b']);
  });
});
