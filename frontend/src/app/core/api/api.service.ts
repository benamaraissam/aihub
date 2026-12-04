import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, throwError } from 'rxjs';
import { AppConfigService } from '../config/app-config.service';
import { toApiError } from './api-error';
import { ApiToken, ApiTokenCreated, AuthConfig, Category, ClientConfigs, GatewayConfig, GatewayUpdate, InstallResult, MarketplaceInfo, Me, StoreInfo, ModerationInput, ModerationQueue, MyInstalls, Page, PublicationStatus, Review, ReviewInput, ServerCreateInput, ServerDetail, ServerListParams, ServerSummary, ServerVersion, ServerVersionInput, SessionToken, CatalogKind, ServerUpdateInput, Share, ShareInput, SkillUpdateInput, Team, TeamDetail, TeamInput, SkillDetail, SkillFileContent, SkillListParams, SkillPublishInput, SkillSummary, SkillUploadInput, SkillValidation, Stats, TagCount, User, Connection, ConnectionDiscovery, AuthorizeUrl, ConnectAccountResult, ConnectionInput, ConnectionTest, ServerTools, DevOpsImportInput, DevOpsProject, DevOpsRepository, DevOpsSkillCandidate, DevOpsStatus, IconResult, SkillSyncResult, OAuthClient, OAuthClientCreated, OAuthClientCreateInput, OAuthClientStatus } from './models';

type QueryValue = string | number | boolean | null | undefined;

/** Builds query params, dropping empty values (same semantics as the React client). */
export function toParams(query?: object): HttpParams {
  let params = new HttpParams();
  if (!query) {
    return params;
  }
  for (const [key, value] of Object.entries(query as Record<string, QueryValue>)) {
    if (value !== undefined && value !== null && value !== '') {
      params = params.set(key, String(value));
    }
  }
  return params;
}

const enc = encodeURIComponent;

function iconForm(file: File): FormData {
  const form = new FormData();
  form.append('file', file, file.name);
  return form;
}

/** Typed client for the MCP Store REST API. Every failure is mapped to an `ApiError`. */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly config = inject(AppConfigService);

  private get<T>(path: string, query?: object): Observable<T> {
    return this.http.get<T>(this.config.url(path), { params: toParams(query) }).pipe(catchError((e: unknown) => throwError(() => toApiError(e))));
  }

  private send<T>(method: 'POST' | 'PUT' | 'PATCH' | 'DELETE', path: string, body?: unknown): Observable<T> {
    return this.http
      .request<T>(method, this.config.url(path), { body: body ?? null })
      .pipe(catchError((e: unknown) => throwError(() => toApiError(e))));
  }

  // ─── Auth ──────────────────────────────────────────────────────────────────
  authConfig(): Observable<AuthConfig> {
    return this.get('/api/auth/config');
  }

  /** Agentic-style sign-in: trades the provider's ID token for a store session token. */
  exchangeToken(provider: string, body: { id_token?: string; access_token?: string }): Observable<SessionToken> {
    return this.send('POST', `/api/auth/${encodeURIComponent(provider)}/token`, body);
  }

  /** Website sign-out: the store forgets the renewable sign-in it kept for this user. */
  logout(): Observable<void> {
    return this.send('POST', '/api/auth/logout');
  }

  me(): Observable<Me> {
    return this.get('/api/auth/me');
  }

  listTokens(): Observable<ApiToken[]> {
    return this.get('/api/auth/tokens');
  }

  createToken(body: { name: string; scopes?: string[]; expires_in_days?: number | null }): Observable<ApiTokenCreated> {
    return this.send('POST', '/api/auth/tokens', body);
  }

  deleteToken(id: string): Observable<void> {
    return this.send('DELETE', `/api/auth/tokens/${enc(id)}`);
  }

  // ─── Catalog ───────────────────────────────────────────────────────────────
  /** Store name and the namespace of suggested server names (`io.<organization>.mcp`). */
  storeInfo(): Observable<StoreInfo> {
    return this.get('/api/store');
  }

  categories(): Observable<Category[]> {
    return this.get('/api/categories');
  }

  tags(): Observable<TagCount[]> {
    return this.get('/api/tags');
  }

  marketplaceInfo(): Observable<MarketplaceInfo> {
    return this.get('/api/marketplace/info');
  }

  // ─── Servers ───────────────────────────────────────────────────────────────
  listServers(params?: ServerListParams): Observable<Page<ServerSummary>> {
    return this.get('/api/servers', params);
  }

  featuredServers(): Observable<ServerSummary[]> {
    return this.get('/api/servers/featured');
  }

  server(slug: string): Observable<ServerDetail> {
    return this.get(`/api/servers/${enc(slug)}`);
  }

  createServer(body: ServerCreateInput): Observable<ServerDetail> {
    return this.send('POST', '/api/servers', body);
  }

  addServerVersion(slug: string, body: ServerVersionInput): Observable<ServerVersion> {
    return this.send('POST', `/api/servers/${enc(slug)}/versions`, body);
  }

  serverConfigs(slug: string, version?: string): Observable<ClientConfigs> {
    return this.get(`/api/servers/${enc(slug)}/configs`, { version });
  }

  serverSkills(slug: string): Observable<SkillSummary[]> {
    return this.get(`/api/servers/${enc(slug)}/skills`);
  }

  /** Replaces the skills bundled with the latest version, without a new version (owner, managers, admins). */
  setServerSkills(slug: string, bundledSkills: string[]): Observable<SkillSummary[]> {
    return this.send('PUT', `/api/servers/${enc(slug)}/skills`, { bundled_skills: bundledSkills });
  }

  installServer(slug: string): Observable<InstallResult> {
    return this.send('POST', `/api/servers/${enc(slug)}/install`);
  }

  uninstallServer(slug: string): Observable<InstallResult> {
    return this.send('DELETE', `/api/servers/${enc(slug)}/install`);
  }

  serverReviews(slug: string): Observable<Review[]> {
    return this.get(`/api/servers/${enc(slug)}/reviews`);
  }

  reviewServer(slug: string, body: ReviewInput): Observable<Review> {
    return this.send('POST', `/api/servers/${enc(slug)}/reviews`, body);
  }

  updateServer(slug: string, body: ServerUpdateInput): Observable<ServerDetail> {
    return this.send('PATCH', `/api/servers/${enc(slug)}`, body);
  }

  /** Deletes the server (owner or admin). */
  deleteServer(slug: string): Observable<void> {
    return this.send('DELETE', `/api/servers/${enc(slug)}`);
  }

  serverJsonUrl(slug: string): string {
    return this.config.url(`/api/servers/${enc(slug)}/server.json`);
  }

  // ─── Skills ────────────────────────────────────────────────────────────────
  listSkills(params?: SkillListParams): Observable<Page<SkillSummary>> {
    return this.get('/api/skills', params);
  }

  featuredSkills(): Observable<SkillSummary[]> {
    return this.get('/api/skills/featured');
  }

  skill(name: string): Observable<SkillDetail> {
    return this.get(`/api/skills/${enc(name)}`);
  }

  validateSkill(body: SkillPublishInput): Observable<SkillValidation> {
    return this.send('POST', '/api/skills/validate', body);
  }

  publishSkill(body: SkillPublishInput): Observable<SkillDetail> {
    return this.send('POST', '/api/skills', body);
  }

  uploadSkill(input: SkillUploadInput): Observable<SkillDetail> {
    const form = new FormData();
    form.append('file', input.file, input.fileName);
    form.append('version', input.version);
    const optional: [string, string | undefined][] = [
      ['changelog', input.changelog],
      ['tags', input.tags],
      ['category_slug', input.category_slug],
      ['repository_url', input.repository_url],
      ['visibility', input.visibility],
    ];
    for (const [key, value] of optional) {
      if (value?.trim()) {
        form.append(key, value.trim());
      }
    }
    return this.send('POST', '/api/skills/upload', form);
  }

  updateSkill(name: string, body: SkillUpdateInput): Observable<SkillDetail> {
    return this.send('PATCH', `/api/skills/${enc(name)}`, body);
  }

  /** Deletes the skill and all its versions (owner or admin). */
  deleteSkill(name: string): Observable<void> {
    return this.send('DELETE', `/api/skills/${enc(name)}`);
  }

  // ─── Sharing & teams ─────────────────────────────────────────────────────────
  // ─── Azure DevOps ──────────────────────────────────────────────────────────
  devOpsStatus(): Observable<DevOpsStatus> {
    return this.get('/api/devops/status');
  }

  /** Microsoft consent page; the API sends the browser back to `returnPath` on this origin. */
  devOpsAuthorizeUrl(returnPath: string): Observable<{ authorization_url: string }> {
    return this.get('/api/devops/authorize', { origin: window.location.origin, return_path: returnPath });
  }

  devOpsPat(organization: string, token: string): Observable<DevOpsStatus> {
    return this.send('PUT', '/api/devops/pat', { organization, token });
  }

  devOpsDisconnect(): Observable<void> {
    return this.send('DELETE', '/api/devops/connection');
  }

  devOpsOrganizations(): Observable<string[]> {
    return this.get('/api/devops/organizations');
  }

  devOpsProjects(organization: string): Observable<DevOpsProject[]> {
    return this.get(`/api/devops/organizations/${enc(organization)}/projects`);
  }

  devOpsRepositories(organization: string, project: string): Observable<DevOpsRepository[]> {
    return this.get(`/api/devops/organizations/${enc(organization)}/projects/${enc(project)}/repositories`);
  }

  devOpsBranches(organization: string, project: string, repositoryId: string): Observable<string[]> {
    return this.get(`/api/devops/organizations/${enc(organization)}/projects/${enc(project)}/repositories/${enc(repositoryId)}/branches`);
  }

  devOpsScan(organization: string, project: string, repositoryId: string, branch: string): Observable<DevOpsSkillCandidate[]> {
    return this.get(`/api/devops/organizations/${enc(organization)}/projects/${enc(project)}/repositories/${enc(repositoryId)}/skills`, { branch });
  }

  devOpsImport(body: DevOpsImportInput): Observable<SkillDetail> {
    return this.send('POST', '/api/devops/import', body);
  }

  syncSkill(name: string): Observable<SkillSyncResult> {
    return this.send('POST', `/api/skills/${enc(name)}/sync`);
  }

  updateSkillSource(name: string, autoUpdate: boolean): Observable<SkillDetail> {
    return this.send('PUT', `/api/skills/${enc(name)}/source`, { auto_update: autoUpdate });
  }

  // ─── Icons ─────────────────────────────────────────────────────────────────
  setServerIcon(slug: string, file: File): Observable<IconResult> {
    return this.send('PUT', `/api/servers/${enc(slug)}/icon`, iconForm(file));
  }

  deleteServerIcon(slug: string): Observable<IconResult> {
    return this.send('DELETE', `/api/servers/${enc(slug)}/icon`);
  }

  setSkillIcon(name: string, file: File): Observable<IconResult> {
    return this.send('PUT', `/api/skills/${enc(name)}/icon`, iconForm(file));
  }

  deleteSkillIcon(name: string): Observable<IconResult> {
    return this.send('DELETE', `/api/skills/${enc(name)}/icon`);
  }

  /** Reads the tools from the running server and saves them in the latest version (owner, managers, admins). */
  discoverTools(slug: string): Observable<ServerTools> {
    return this.send('POST', `/api/servers/${enc(slug)}/tools/discover`);
  }

  // ─── Remote connections ────────────────────────────────────────────────────
  connection(slug: string): Observable<Connection> {
    return this.get(`/api/servers/${enc(slug)}/connection`);
  }

  updateConnection(slug: string, body: ConnectionInput): Observable<Connection> {
    return this.send('PUT', `/api/servers/${enc(slug)}/connection`, body);
  }

  /** Reads what the server advertises (OAuth metadata, `WWW-Authenticate`) and suggests a mode. */
  discoverConnection(slug: string): Observable<ConnectionDiscovery> {
    return this.send('POST', `/api/servers/${enc(slug)}/connection/discover`);
  }

  testConnection(slug: string): Observable<ConnectionTest> {
    return this.send('POST', `/api/servers/${enc(slug)}/connection/test`);
  }

  setConnectionKey(slug: string, apiKey: string): Observable<Connection> {
    return this.send('PUT', `/api/servers/${enc(slug)}/connection/credential`, { api_key: apiKey });
  }

  disconnect(slug: string): Observable<Connection> {
    return this.send('DELETE', `/api/servers/${enc(slug)}/connection/credential`);
  }

  /** Per-user authorization: URL of the server's authorization server for the caller's one-time authorization. */
  connectAccount(slug: string, returnPath: string): Observable<AuthorizeUrl> {
    return this.send('POST', `/api/servers/${enc(slug)}/connection/authorize`, { return_path: returnPath });
  }

  /** Relays the authorization server's code (from `/connections/callback`); only the user who started may complete. */
  completeConnection(code: string, state: string): Observable<ConnectAccountResult> {
    return this.send('POST', '/api/connections/callback', { code, state });
  }

  shares(kind: CatalogKind, id: string): Observable<Share[]> {
    return this.get(`/api/${kind}/${enc(id)}/shares`);
  }

  share(kind: CatalogKind, id: string, body: ShareInput): Observable<Share> {
    return this.send('POST', `/api/${kind}/${enc(id)}/shares`, body);
  }

  unshare(kind: CatalogKind, id: string, shareId: string): Observable<void> {
    return this.send('DELETE', `/api/${kind}/${enc(id)}/shares/${enc(shareId)}`);
  }

  teams(): Observable<Team[]> {
    return this.get('/api/teams');
  }

  team(id: string): Observable<TeamDetail> {
    return this.get(`/api/teams/${enc(id)}`);
  }

  createTeam(body: TeamInput): Observable<TeamDetail> {
    return this.send('POST', '/api/teams', body);
  }

  updateTeam(id: string, body: TeamInput): Observable<TeamDetail> {
    return this.send('PUT', `/api/teams/${enc(id)}`, body);
  }

  deleteTeam(id: string): Observable<void> {
    return this.send('DELETE', `/api/teams/${enc(id)}`);
  }

  addTeamMember(id: string, userId: string): Observable<TeamDetail> {
    return this.send('POST', `/api/teams/${enc(id)}/members`, { user_id: userId });
  }

  removeTeamMember(id: string, userId: string): Observable<TeamDetail> {
    return this.send('DELETE', `/api/teams/${enc(id)}/members/${enc(userId)}`);
  }

  searchUsers(q: string): Observable<User[]> {
    return this.get('/api/users', { q });
  }

  skillFile(name: string, path: string, version?: string): Observable<SkillFileContent> {
    const encodedPath = path.split('/').map(enc).join('/');
    return this.get(`/api/skills/${enc(name)}/files/${encodedPath}`, { version });
  }

  skillDownloadUrl(name: string, version?: string): string {
    const query = toParams({ version }).toString();
    return this.config.url(`/api/skills/${enc(name)}/download${query ? `?${query}` : ''}`);
  }

  installSkill(name: string): Observable<InstallResult> {
    return this.send('POST', `/api/skills/${enc(name)}/install`);
  }

  uninstallSkill(name: string): Observable<InstallResult> {
    return this.send('DELETE', `/api/skills/${enc(name)}/install`);
  }

  // ─── Me ────────────────────────────────────────────────────────────────────
  myServers(): Observable<ServerSummary[]> {
    return this.get('/api/me/servers');
  }

  mySkills(): Observable<SkillSummary[]> {
    return this.get('/api/me/skills');
  }

  myInstalls(): Observable<MyInstalls> {
    return this.get('/api/me/installs');
  }

  // ─── Admin ─────────────────────────────────────────────────────────────────
  adminStats(): Observable<Stats> {
    return this.get('/api/admin/stats');
  }

  adminQueue(status: PublicationStatus = 'pending'): Observable<ModerationQueue> {
    return this.get('/api/admin/queue', { status });
  }

  moderateServer(id: string, body: ModerationInput): Observable<ServerSummary> {
    return this.send('POST', `/api/admin/servers/${enc(id)}/moderate`, body);
  }

  moderateSkill(id: string, body: ModerationInput): Observable<SkillSummary> {
    return this.send('POST', `/api/admin/skills/${enc(id)}/moderate`, body);
  }

  adminUsers(): Observable<User[]> {
    return this.get('/api/admin/users');
  }

  gateway(serverId: string): Observable<GatewayConfig> {
    return this.get(`/api/admin/servers/${enc(serverId)}/gateway`);
  }

  configureGateway(serverId: string, body: GatewayUpdate): Observable<GatewayConfig> {
    return this.send('PUT', `/api/admin/servers/${enc(serverId)}/gateway`, body);
  }

  // ─── Admin: OAuth client applications ────────────────────────────────────────
  oauthClients(): Observable<OAuthClient[]> {
    return this.get('/api/admin/oauth-clients');
  }

  createOAuthClient(body: OAuthClientCreateInput): Observable<OAuthClientCreated> {
    return this.send('POST', '/api/admin/oauth-clients', body);
  }

  setOAuthClientStatus(id: string, status: OAuthClientStatus): Observable<OAuthClient> {
    return this.send('PUT', `/api/admin/oauth-clients/${enc(id)}/status`, { status });
  }

  revokeOAuthClient(id: string): Observable<{ revoked: number }> {
    return this.send('POST', `/api/admin/oauth-clients/${enc(id)}/revoke`);
  }

  deleteOAuthClient(id: string): Observable<void> {
    return this.send('DELETE', `/api/admin/oauth-clients/${enc(id)}`);
  }
}
