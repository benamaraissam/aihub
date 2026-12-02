/**
 * Wire types of the MCP Store REST API (snake_case JSON, lowercase enum values).
 * Mirrors backend/src/McpStore.Application/DTOs.
 */

export type AuthType = 'none' | 'oauth2' | 'api_key';
export type PublicationStatus = 'draft' | 'pending' | 'approved' | 'rejected' | 'archived';
export type TransportType = 'stdio' | 'streamable-http' | 'sse';
export type PackageRegistry = 'npm' | 'pypi' | 'oci' | 'nuget' | 'remote' | 'binary';
export type JsonObject = Record<string, unknown>;
/** `public`: listed for everyone once approved; `private`: owner, shares and admins only. */
export type Visibility = 'public' | 'private';
/** `viewer` = read-only, `manager` = edit, publish versions and share. */
export type ShareRole = 'viewer' | 'manager';
/** The caller's effective permission on a server or skill. */
export type AccessLevel = 'none' | 'viewer' | 'manager' | 'owner' | 'admin';

/** Kind of identity provider (store extra), used for the sign-in button. */
export type AuthProviderKind = 'azuread' | 'duende' | 'keycloak' | 'oidc' | 'dev';

/** One provider of `GET /api/auth/config`, Agentic schema; `displayName`, `kind` and `redirectUri` are store extras. */
export interface AuthProvider {
  /** Configured name (`AzureAd`, `Duende`, `Dev`, …): OIDC config id and callback `/auth/callback/{name}`. */
  name: string;
  type: 'FrontendOidc';
  authority: string;
  /** The SPA's public app (`SpaClientId`). */
  clientId: string;
  scopes: string;
  tenantId?: string | null;
  displayName: string;
  kind: AuthProviderKind;
  /** Redirect URI registered at the provider (absolute or a path); absent = `{origin}/auth/callback/{name}`. */
  redirectUri?: string | null;
}

/** `GET /api/auth/config` (Agentic schema). */
export interface AuthConfig {
  providers: AuthProvider[];
}

export interface User {
  id: string;
  username: string;
  display_name: string | null;
  email: string | null;
  avatar_url: string | null;
  is_admin: boolean;
  created_at: string;
}

/** `POST /api/auth/{provider}/token`: store session issued after a provider sign-in. */
export interface SessionToken {
  token: string;
  expires_at: string;
  provider: string;
  user: User;
}

export interface Me extends User {
  issuer: string;
  roles: string[];
  scopes: string[];
  token_kind: 'jwt' | 'opaque' | 'pat';
}

export interface ApiToken {
  id: string;
  name: string;
  prefix: string;
  scopes: string[];
  created_at: string;
  expires_at: string | null;
  last_used_at: string | null;
}

export interface ApiTokenCreated extends ApiToken {
  token: string;
}

export interface Category {
  id: string;
  slug: string;
  name: string;
  description: string | null;
  icon: string | null;
  server_count: number;
  skill_count: number;
}

export interface TagCount {
  tag: string;
  count: number;
}

export interface EnvVar {
  name: string;
  description?: string | null;
  required?: boolean;
  secret?: boolean;
  default?: string | null;
}

export interface HeaderDefinition {
  name: string;
  value?: string | null;
  description?: string | null;
  secret?: boolean;
}

export interface ToolManifest {
  name: string;
  description?: string | null;
  inputSchema?: JsonObject | null;
}

/** `POST /api/servers/{slug}/tools/discover`: the tools read from the running server, saved in the latest version. */
export interface ServerTools {
  version: string;
  tools: ToolManifest[];
  /** `remote`: the remote URL with the store's credentials; `gateway`: the package hosted by the store. */
  source: 'remote' | 'gateway';
}

export interface ServerVersion {
  id: string;
  version: string;
  changelog: string | null;
  is_latest: boolean;
  transport: TransportType;
  registry_type: PackageRegistry;
  package_identifier: string | null;
  remote_url: string | null;
  runtime_hint: string | null;
  run_args: string[];
  env_vars: EnvVar[];
  headers: HeaderDefinition[];
  tools: ToolManifest[];
  resources: JsonObject[];
  prompts: JsonObject[];
  bundled_skills: string[];
  created_at: string;
}

export interface ServerVersionInput {
  version: string;
  changelog?: string | null;
  transport: TransportType;
  registry_type: PackageRegistry;
  package_identifier?: string | null;
  remote_url?: string | null;
  runtime_hint?: string | null;
  run_args: string[];
  env_vars: EnvVar[];
  headers: HeaderDefinition[];
  tools: ToolManifest[];
  resources: JsonObject[];
  prompts: JsonObject[];
  bundled_skills: string[];
}

export interface OAuthResourceMetadata {
  resource?: string | null;
  authorization_servers: string[];
  scopes_supported: string[];
  bearer_methods_supported?: string[];
  resource_documentation?: string | null;
}

/** Effective icon after an upload or removal. */
export interface IconResult {
  icon_url: string | null;
}

export interface ServerSummary {
  id: string;
  name: string;
  slug: string;
  title: string;
  summary: string;
  icon_url: string | null;
  tags: string[];
  auth_type: AuthType;
  status: PublicationStatus;
  is_featured: boolean;
  is_verified: boolean;
  gateway_enabled: boolean;
  gateway_url: string | null;
  visibility: Visibility;
  install_count: number;
  rating_avg: number;
  rating_count: number;
  updated_at: string;
  category: Category | null;
  owner: User;
  latest_version: ServerVersion | null;
}

export interface ServerDetail extends ServerSummary {
  readme: string;
  /** Behind the gateway: headers each user sets in their MCP client, forwarded to the server. */
  client_headers?: string[];
  homepage: string | null;
  repository_url: string | null;
  license: string | null;
  oauth_metadata: OAuthResourceMetadata | null;
  moderation_note: string | null;
  created_at: string;
  versions: ServerVersion[];
  installed: boolean;
  access: AccessLevel;
}

export interface ServerUpdateInput {
  title?: string;
  summary?: string;
  readme?: string;
  /** Empty string clears it. */
  homepage?: string;
  repository_url?: string;
  license?: string;
  tags?: string[];
  category_slug?: string | null;
  visibility?: Visibility;
}

export interface ServerCreateInput {
  name: string;
  title: string;
  summary: string;
  readme: string;
  icon_url?: string | null;
  homepage?: string | null;
  repository_url?: string | null;
  license?: string | null;
  tags: string[];
  category_slug?: string | null;
  /** Omitted: derived by the API (package with a secret variable → api_key); remote servers set it from their Connection. */
  auth_type?: AuthType;
  oauth_metadata?: OAuthResourceMetadata | null;
  visibility: Visibility;
  initial_version: ServerVersionInput;
}

export interface Review {
  id: string;
  rating: number;
  title: string | null;
  body: string | null;
  created_at: string;
  user: User;
}

export interface ReviewInput {
  rating: number;
  title?: string;
  body?: string;
}

export interface Page<T> {
  items: T[];
  total: number;
  page: number;
  page_size: number;
}

export interface ClientConfigSet {
  claude_desktop: JsonObject;
  cursor: JsonObject;
  vscode: JsonObject;
  cli: string;
}

/** A header each user sets in their MCP client; the gateway forwards it to the server (never stored). */
export interface ClientHeader {
  /** Header the server expects. */
  name: string;
  /** Header the client sends (`X-Upstream-Authorization` for `Authorization`). */
  client_name: string;
}

export interface ClientConfigs extends ClientConfigSet {
  mode: 'remote' | 'gateway' | 'local';
  url?: string;
  client_headers?: ClientHeader[];
  claude_code_plugin?: JsonObject;
  local_stdio?: ClientConfigSet;
}

export interface InstallResult {
  installed: boolean;
  install_count: number;
}

export interface GatewayConfig {
  enabled: boolean;
  url: string | null;
  env_keys: string[];
  running: boolean;
  error: string | null;
  tools: string[];
}

export interface GatewayUpdate {
  enabled: boolean;
  env: Record<string, string>;
  remove_env: string[];
}

export interface SkillFile {
  id: string;
  path: string;
  size: number;
  is_binary: boolean;
  executable: boolean;
}

export interface SkillFileContent extends SkillFile {
  content: string;
}

export interface SkillVersion {
  id: string;
  version: string;
  is_latest: boolean;
  changelog: string | null;
  frontmatter: JsonObject;
  allowed_tools: string[];
  compatibility: string | null;
  total_bytes: number;
  created_at: string;
  files: SkillFile[];
}

export interface SkillSummary {
  id: string;
  name: string;
  description: string;
  /** Uploaded icon (absolute URL), if any. */
  icon_url: string | null;
  license: string | null;
  tags: string[];
  status: PublicationStatus;
  visibility: Visibility;
  is_featured: boolean;
  install_count: number;
  updated_at: string;
  category: Category | null;
  owner: User;
  latest_version: SkillVersion | null;
}

export interface SkillDetail extends SkillSummary {
  repository_url: string | null;
  moderation_note: string | null;
  created_at: string;
  body_markdown: string;
  versions: SkillVersion[];
  installed: boolean;
  access: AccessLevel;
  /** Git folder the skill is synchronised from (Azure DevOps). */
  source: SkillSource | null;
}

export interface SkillUpdateInput {
  tags?: string[];
  category_slug?: string | null;
  repository_url?: string | null;
  visibility?: Visibility;
}

export interface SkillFileInput {
  path: string;
  content: string;
  is_binary?: boolean;
  executable?: boolean;
}

export interface SkillPublishInput {
  version: string;
  changelog?: string | null;
  files: SkillFileInput[];
  tags: string[];
  category_slug?: string | null;
  repository_url?: string | null;
  visibility?: Visibility;
}

export interface SkillUploadInput {
  file: Blob;
  fileName: string;
  version: string;
  changelog?: string;
  tags?: string;
  category_slug?: string;
  repository_url?: string;
  visibility?: Visibility;
}

export interface SkillValidation {
  name: string;
  description: string;
  license: string | null;
  allowed_tools: string[];
  compatibility: string | null;
  frontmatter: JsonObject;
  files: { path: string; size: number }[];
  total_bytes: number;
}

/** Store name and naming defaults (`Store:Organization`). */
export interface StoreInfo {
  app_name: string;
  organization: string;
  /** Namespace of suggested MCP server names, e.g. `io.contoso.mcp`. */
  server_namespace: string;
}

export interface MarketplaceInfo {
  name: string;
  git_http_url: string;
  git_file_uri: string;
  json_url: string;
  plugins: string[];
  vscode?: { setting: string; note: string } | null;
}

export interface Stats {
  servers_total: number;
  servers_pending: number;
  skills_total: number;
  skills_pending: number;
  users_total: number;
  installs_total: number;
}

export interface ModerationInput {
  status: PublicationStatus;
  note?: string | null;
  is_featured?: boolean | null;
  is_verified?: boolean | null;
}

export interface ModerationQueue {
  servers: ServerSummary[];
  skills: SkillSummary[];
}

export interface MyInstalls {
  servers: ServerSummary[];
  skills: SkillSummary[];
}

export type ServerSort = 'popular' | 'recent' | 'rating' | 'name';
export type SkillSort = 'popular' | 'recent' | 'name';

export interface ServerListParams {
  q?: string;
  category?: string;
  tag?: string;
  auth?: AuthType | '';
  transport?: TransportType | '';
  sort?: ServerSort;
  page?: number;
  page_size?: number;
  /** Only servers behind the store gateway. */
  gateway?: boolean;
}

export interface SkillListParams {
  q?: string;
  category?: string;
  tag?: string;
  sort?: SkillSort;
  page?: number;
  page_size?: number;
}

// ─── Teams & sharing ─────────────────────────────────────────────────────────
export interface Team {
  id: string;
  name: string;
  slug: string;
  description: string | null;
  member_count: number;
  is_member: boolean;
}

export interface TeamDetail extends Team {
  members: User[];
}

export interface TeamInput {
  name: string;
  description?: string | null;
}

export interface Share {
  id: string;
  role: ShareRole;
  user: User | null;
  team: Team | null;
  created_at: string;
}

export interface ShareInput {
  user_id?: string;
  team_id?: string;
  role: ShareRole;
}

export type CatalogKind = 'servers' | 'skills';

/** Manage rights: edit, publish versions and share. */
export function canManage(access: AccessLevel | undefined): boolean {
  return access === 'manager' || access === 'owner' || access === 'admin';
}

// ─── Remote connections ───────────────────────────────────────────────────────
/** `oauth_on_behalf_of` is accepted on save (legacy) and comes back as `oauth_user` + `on_behalf_of`. */
export type ConnectionMode = 'none' | 'api_key' | 'oauth_client_credentials' | 'oauth_user' | 'oauth_on_behalf_of';

/** How the store gets each user's token when it acts as each user. */
export type UserTokenMethod = 'on_behalf_of' | 'token_exchange' | 'authorization';

export interface UserCredential {
  required: boolean;
  connected: boolean;
  expires_at: string | null;
  /** Who the server sees (per-user authorization), when known. */
  account?: string | null;
}

/** How the store authenticates to a remote MCP server. Secrets are never returned, only `has_*` flags. */
export interface Connection {
  mode: ConnectionMode;
  is_remote: boolean;
  remote_url: string | null;
  header_name: string;
  header_prefix: string;
  per_user: boolean;
  user_method: UserTokenMethod | null;
  authorization_endpoint: string | null;
  token_endpoint: string | null;
  registration_endpoint: string | null;
  /** Redirect URI to register for the store at the server's authorization server (managers only). */
  redirect_uri: string | null;
  /** The client id was registered automatically (RFC 7591). */
  client_registered: boolean;
  /** Own client of the service account / per-user authorization; null = the store's application (`app_client_id`). */
  client_id: string | null;
  /** Client id of the store's application (AuthProviders), used by default and for On-Behalf-Of. */
  app_client_id: string | null;
  scopes: string | null;
  resource: string | null;
  has_api_key: boolean;
  has_client_secret: boolean;
  proxy_enabled: boolean;
  proxy_url: string | null;
  can_configure: boolean;
  credential: UserCredential;
}

/** Secrets: omit (undefined/null) to keep, empty string to clear. */
export interface ConnectionInput {
  mode: ConnectionMode;
  header_name?: string | null;
  header_prefix?: string | null;
  per_user?: boolean;
  /** Act as each user: omit to let the store pick (Entra ID → On-Behalf-Of, else authorization). */
  user_method?: UserTokenMethod | null;
  api_key?: string | null;
  authorization_endpoint?: string | null;
  token_endpoint?: string | null;
  registration_endpoint?: string | null;
  client_id?: string | null;
  client_secret?: string | null;
  scopes?: string | null;
  resource?: string | null;
  proxy_enabled?: boolean | null;
}

export interface ConnectionDiscovery {
  requires_auth: boolean;
  resource: string | null;
  authorization_servers: string[];
  authorization_endpoint: string | null;
  token_endpoint: string | null;
  registration_endpoint: string | null;
  scopes_supported: string[];
  grant_types_supported: string[];
  /** The mode that fits what the server advertises. */
  suggested_mode: ConnectionMode;
  suggested_user_method: UserTokenMethod | null;
  message: string | null;
}

export interface AuthorizeUrl {
  authorization_url: string;
}

export interface ConnectAccountResult {
  return_path: string;
}

export interface ConnectionTest {
  ok: boolean;
  server_name: string | null;
  tools: string[];
  error: string | null;
}

// ─── Azure DevOps ─────────────────────────────────────────────────────────────
export interface DevOpsStatus {
  oauth_available: boolean;
  connected: boolean;
  kind: 'oauth' | 'pat' | null;
  organization: string | null;
  account_name: string | null;
  expires_at: string | null;
  redirect_uri: string | null;
}

export interface DevOpsProject {
  id: string;
  name: string;
}

export interface DevOpsRepository {
  id: string;
  name: string;
  default_branch: string | null;
  web_url: string | null;
}

export interface DevOpsSkillCandidate {
  path: string;
  name: string | null;
  description: string | null;
  error: string | null;
  existing_skill: string | null;
  synced_from_here: boolean;
}

export interface DevOpsImportInput {
  organization: string;
  project: string;
  repository_id: string;
  branch: string;
  path: string;
  auto_update: boolean;
  visibility?: Visibility;
  category_slug?: string | null;
  tags?: string[];
}

export interface SkillSource {
  provider: string;
  organization: string;
  project: string;
  repository: string;
  branch: string;
  path: string;
  last_commit: string | null;
  auto_update: boolean;
  last_sync_at: string | null;
  last_error: string | null;
  web_url: string;
}

export interface SkillSyncResult {
  updated: boolean;
  version: string | null;
  commit: string | null;
  error: string | null;
}

// ─── OAuth authorization server (client applications) ─────────────────────────
export type OAuthClientKind = 'dynamic' | 'metadata_document' | 'manual';
export type OAuthClientStatus = 'active' | 'pending' | 'blocked';

/** An application allowed to get MCP access tokens from the store (users still sign in with Entra ID / Duende). */
export interface OAuthClient {
  id: string;
  client_id: string;
  name: string;
  kind: OAuthClientKind;
  status: OAuthClientStatus;
  redirect_uris: string[];
  confidential: boolean;
  client_uri: string | null;
  logo_uri: string | null;
  software_id: string | null;
  software_version: string | null;
  created_at: string;
  last_used_at: string | null;
  active_grants: number;
}

export interface OAuthClientCreateInput {
  name: string;
  redirect_uris: string[];
  confidential: boolean;
}

/** `client_secret` is only returned once, when a confidential client is created. */
export interface OAuthClientCreated {
  client: OAuthClient;
  client_secret: string | null;
}
