/**
 * Wire types of the MCP Store REST API (snake_case JSON, lowercase enum values).
 * Mirrors backend/src/McpStore.Application/DTOs.
 */

export type AuthType = 'none' | 'oauth2' | 'api_key';
export type PublicationStatus = 'draft' | 'pending' | 'approved' | 'rejected' | 'archived';
export type TransportType = 'stdio' | 'streamable-http' | 'sse';
export type PackageRegistry = 'npm' | 'pypi' | 'oci' | 'nuget' | 'remote' | 'binary';
export type JsonObject = Record<string, unknown>;

export type AuthProviderType = 'azuread' | 'duende' | 'keycloak' | 'oidc' | 'dev';

/** A sign-in provider (Authorization Code + PKCE, public client). */
export interface AuthProvider {
  /** Stable id, also the OIDC config id (`azuread`, `duende`, `dev`, …). */
  name: string;
  type: AuthProviderType;
  display_name: string;
  issuer: string;
  client_id: string;
  scopes: string;
  audience: string | null;
  /** Redirect URI registered at the provider (absolute or a path, case-sensitive); default `{origin}/auth/callback/{name}`. */
  redirect_uri?: string | null;
}

/** `GET /api/auth/config`: the top-level fields describe the primary provider. */
export interface AuthConfig {
  mode: 'oidc' | 'dev';
  issuer: string;
  client_id: string;
  scopes: string;
  audience: string | null;
  authorization_endpoint?: string | null;
  token_endpoint?: string | null;
  end_session_endpoint?: string | null;
  /** Enabled providers in button order (absent on older APIs). */
  providers?: AuthProvider[];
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
  homepage: string | null;
  repository_url: string | null;
  license: string | null;
  oauth_metadata: OAuthResourceMetadata | null;
  moderation_note: string | null;
  created_at: string;
  versions: ServerVersion[];
  installed: boolean;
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
  auth_type: AuthType;
  oauth_metadata?: OAuthResourceMetadata | null;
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

export interface ClientConfigs extends ClientConfigSet {
  mode: 'remote' | 'gateway' | 'local';
  url?: string;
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
  license: string | null;
  tags: string[];
  status: PublicationStatus;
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
}

export interface SkillUploadInput {
  file: Blob;
  fileName: string;
  version: string;
  changelog?: string;
  tags?: string;
  category_slug?: string;
  repository_url?: string;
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
}

export interface SkillListParams {
  q?: string;
  category?: string;
  tag?: string;
  sort?: SkillSort;
  page?: number;
  page_size?: number;
}
