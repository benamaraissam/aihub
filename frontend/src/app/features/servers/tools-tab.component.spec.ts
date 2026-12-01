import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { API, server } from '../../../testing/fixtures';
import { AccessLevel, ServerDetail, ServerTools, ServerVersion, ToolManifest } from '../../core/api/models';
import { AppConfigService } from '../../core/config/app-config.service';
import { toolParameters, ToolsTabComponent } from './tools-tab.component';

const version = (tools: ToolManifest[]): ServerVersion => ({
  id: 'v1',
  version: '1.0.0',
  changelog: null,
  is_latest: true,
  transport: 'streamable-http',
  registry_type: 'remote',
  package_identifier: null,
  remote_url: 'https://mcp.example.com/mcp',
  runtime_hint: null,
  run_args: [],
  env_vars: [],
  headers: [],
  tools,
  resources: [],
  prompts: [],
  bundled_skills: [],
  created_at: '2026-12-01T00:00:00Z',
});

const detail = (access: AccessLevel, tools: ToolManifest[]): ServerDetail => ({
  ...server({ slug: 'remote-docs', latest_version: version(tools) }),
  readme: '',
  homepage: null,
  repository_url: null,
  license: null,
  oauth_metadata: null,
  moderation_note: null,
  created_at: '2026-12-01T00:00:00Z',
  versions: [version(tools)],
  installed: false,
  access,
});

describe('toolParameters', () => {
  it('lists top-level properties, required first, with their type', () => {
    expect(
      toolParameters({ type: 'object', properties: { topic: { type: 'string' }, libraryId: { type: 'string', description: 'The id' } }, required: ['libraryId'] }),
    ).toEqual([
      { name: 'libraryId', type: 'string', description: 'The id', required: true },
      { name: 'topic', type: 'string', description: null, required: false },
    ]);
    expect(toolParameters(null)).toEqual([]);
    expect(toolParameters({ type: 'object' })).toEqual([]);
  });
});

describe('ToolsTabComponent', () => {
  let fixture: ComponentFixture<ToolsTabComponent>;
  let http: HttpTestingController;
  let el: HTMLElement;
  let emitted: ServerTools[];

  const settle = async () => {
    TestBed.tick();
    await new Promise((r) => setTimeout(r));
    TestBed.tick();
  };

  const create = async (s: ServerDetail) => {
    TestBed.configureTestingModule({ imports: [ToolsTabComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    TestBed.inject(AppConfigService).set({ apiBaseUrl: API });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ToolsTabComponent);
    fixture.componentRef.setInput('server', s);
    emitted = [];
    fixture.componentInstance.discovered.subscribe((r) => emitted.push(r));
    el = fixture.nativeElement as HTMLElement;
    await settle();
  };

  afterEach(() => http.verify());

  it('reads the tools from the server the first time a manager opens an empty list', async () => {
    await create(detail('owner', []));
    const req = http.expectOne(`${API}/api/servers/remote-docs/tools/discover`);
    expect(req.request.method).toBe('POST');
    req.flush({ version: '1.0.0', source: 'remote', tools: [{ name: 'query-docs' }] } satisfies ServerTools);
    await settle();
    expect(emitted).toHaveLength(1);
    expect(emitted[0].tools[0].name).toBe('query-docs');
  });

  it('shows the declared tools to viewers without calling the server', async () => {
    await create(detail('viewer', [{ name: 'echo', description: 'Echo', inputSchema: { type: 'object', properties: { text: { type: 'string' } }, required: ['text'] } }]));
    http.expectNone(`${API}/api/servers/remote-docs/tools/discover`);
    expect(el.querySelectorAll('[data-testid="tool"]')).toHaveLength(1);
    expect(el.textContent).toContain('text: string');
    expect(el.querySelector('[data-testid="discover-tools"]')).toBeNull();
  });

  it('explains a failed discovery', async () => {
    await create(detail('admin', []));
    http.expectOne(`${API}/api/servers/remote-docs/tools/discover`).flush({ title: 'The server did not answer: 401' }, { status: 502, statusText: 'Bad Gateway' });
    await settle();
    expect(el.querySelector('[data-testid="discover-error"]')?.textContent).toContain('401');
  });
});
