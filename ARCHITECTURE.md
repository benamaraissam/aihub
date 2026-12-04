# MCP Store — Architecture

> Source of truth is the code. If this document and the code diverge, fix one of them in the same change.

MCP Store is a self-hostable registry of **Model Context Protocol servers** and **Agent Skills**. It is a
.NET 10 + Angular 21 rebuild of the Python/FastAPI + React reference implementation (`ai hub`), keeping
its behaviour (REST contract, MCP endpoint, skills extension, gateway, Git marketplace) while adopting the
solution layout, coding conventions and visual language of the *Agentic* template.

## 1. What we reuse

### From the reference implementation (`ai hub`) — behaviours, not code

| Area | Behaviour carried over |
| --- | --- |
| Auth | Provider-generic OAuth 2.0 / OIDC (discovery → JWKS → JWT `iss`/`exp`/`aud`), claim normalisation (`roles`, `role`, Keycloak `realm_access.roles`, `scp`/`scope`), opaque-token fallback through `userinfo`, admin role mapping, user upsert keyed by `issuer`+`subject`. Personal access tokens `mcps_…` (SHA-256 at rest). `401` + `WWW-Authenticate: Bearer resource_metadata=…` (RFC 9728) and the `/.well-known/*` documents. |
| Dev IdP | Built-in OIDC issuer at `/dev-idp`: discovery, JWKS, authorize + PKCE S256 (login page), token (code + refresh), userinfo, Dynamic Client Registration (RFC 7591), end_session. Demo users `admin`/`alice`/`bob`. |
| Registry | Reverse-DNS server names, slug, versions (npm/pypi/oci/nuget/binary stdio packages or remote streamable-http/sse), env vars, headers, tools/resources/prompts manifest, bundled skills, moderation (`pending` → `approved`/`rejected`), featured/verified, reviews (one per user, aggregate rating), installs, `server.json` export, remote-first client config snippets. |
| Skills | Agent Skills validation (frontmatter `name` 1–64 `a-z0-9-`, `description` 1–1024 without tags, known keys only, folder == name, any sub-folders (`scripts/` marked executable), per-file / total limits, no traversal, dotfiles and dot-folders skipped), JSON or zip publish, immutable versions, file browser, raw `SKILL.md`, zip download. |
| Icons | Uploaded server / skill icons (PNG, JPEG, WebP, safe SVG ≤ 256 KB, sniffed from the bytes) in `catalog_icons`, served at `/api/icons/{random id}` (capability URL, immutable cache, `nosniff` + sandbox CSP); exposed as `icon_url` and `server.json` `icons`. |
| MCP | `/mcp` Streamable HTTP, bearer-protected; tools `search_servers`, `get_server`, `search_skills`, `get_skill`, `read_skill_file`; MCP Skills extension `io.modelcontextprotocol/skills` (`skills/list`, `skills/get`, `resources/directory/read`, `skill://` resources with `sha256:` digests). |
| Gateway | `/gateway/{slug}/mcp`: admin-enabled per server; stdio packages spawned by the store (npx/uvx/docker/binary) with admin-provided env; remote servers wrapped with admin-provided HTTP headers. Lazy start, status, eviction on config change. Upstream secrets never leak into configs/server.json/marketplace. |
| Marketplace | Generated Git repo (`.claude-plugin/marketplace.json`, `plugins/<name>/{.claude-plugin/plugin.json,.mcp.json,skills/…}`), only `type: "http"` MCP entries, served over Git smart HTTP at `/marketplace.git`, fingerprint-based regeneration; `/marketplace.json` with archive sources; `/api/marketplace/info`; Registry API v0 at `/v0/servers`. |
| Tests | Every Python test (`backend/tests/*.py`) has an equivalent xUnit test (see §7). |

### From the Agentic template

| Area | Convention |
| --- | --- |
| Solution | Clean Architecture, four projects with strictly inward references: `Domain ← Application ← Infrastructure ← Api`, tests per layer under `tests/`. |
| Code style | Controllers in the API project with XML doc comments, `*Entity` domain entities, application services behind `I*Service` interfaces, DTOs in `Application/DTOs`, `Directory.Build.props` shared settings. |
| Auth | JwtBearer + `angular-auth-oidc-client` with the OIDC configuration loaded at runtime from `GET /api/auth/config` (the template's `oidc-config.loader.ts` pattern). |
| UI | `src/design-system.css` tokens copied verbatim (indigo → violet brand gradient, slate neutrals, light/dark surfaces), Tailwind theme mapped to CSS variables (`surface-*`, `ink-*`, `line-*`), fixed collapsible sidebar + glass header shell, `ThemeService` toggling `data-theme` + `.dark`, cards with `shadow-card`. Jest + `jest-preset-angular`, multi-stage Dockerfile served by nginx. |

What we deliberately do differently from Agentic: no Mapster (explicit DTO projections are clearer for a
public contract), no repository-per-entity layer (application services use an `IStoreDbContext`
abstraction over EF Core, which keeps queries composable and testable with SQLite in-memory), analyzers
with warnings-as-errors and central package management.

## 2. Topology

```
 Angular 21 SPA (frontend/, :4200)           MCP clients (VS Code, Claude Code, …)
   │ PKCE via angular-auth-oidc-client          │ Streamable HTTP + OAuth (store AS, /oauth)
   ▼                                            ▼
 ┌──────────────────────────────── McpStore.Api (:5080) ───────────────────────────────┐
 │ /api/*  REST controllers         /mcp            store MCP server + skills extension │
 │ /dev-idp/*  dev OIDC issuer      /gateway/{slug}/mcp   proxy to hosted/remote server │
 │ /.well-known/*  RFC 9728/8414    /marketplace.git  git smart HTTP  /v0/*  registry   │
 │ /oauth/*  MCP authorization server (DCR, CIMD, PKCE) → sign-in at Entra / Duende / … │
 └───────┬───────────────────────────────┬──────────────────────────────┬──────────────┘
         │ EF Core 10                    │ stdio / HTTP                  │ git http-backend
   PostgreSQL 17 (default) / SQLite (tests)   npx · uvx · docker · remote     data/marketplace.git
```

Any OIDC issuer can replace the dev IdP (Duende IdentityServer, Microsoft Entra ID, Keycloak, Auth0…):
only settings change.

## 3. Backend solution (`backend/McpStore.sln`)

```
src/McpStore.Domain          Entities (ServerEntity, ServerVersionEntity, SkillEntity, …), enums,
                             domain rules (naming, slugify, version ordering). No dependencies.
src/McpStore.Application     Use cases: services + interfaces, DTOs, FluentValidation validators,
                             skill package parser (YamlDotNet), registry export (server.json, client
                             configs), plugin packaging, skills-extension projections, abstractions
                             (IStoreDbContext, ICurrentUser, IGatewayRuntime, IGitMarketplace,
                             ISecretProtector, IClock), application exceptions.
src/McpStore.Infrastructure  EF Core DbContext + migrations (PostgreSQL default + SQLite), no seed data, Data
                             Protection secret protector, gateway runtime (MCP C# SDK clients over
                             stdio/HTTP), Git marketplace repository + http-backend CGI bridge.
src/McpStore.Api             ASP.NET Core host: Program.cs, controllers, authentication (JwtBearer,
                             PAT, opaque/userinfo schemes behind a policy scheme), dev IdP, MCP server
                             (/mcp) + skills extension handlers, gateway endpoint, problem details,
                             rate limiting, health checks, OpenAPI.
tests/McpStore.Domain.Tests        pure unit tests
tests/McpStore.Application.Tests   services/parser/export tests on SQLite in-memory + NSubstitute
tests/McpStore.Api.Tests           WebApplicationFactory integration tests (dev IdP login, REST, MCP
                                   conformance, gateway with real stdio/HTTP upstreams, git clone)
```

### Request pipeline

`Serilog request logging → ProblemDetails/exception handler → CORS → rate limiter → authentication
(policy scheme: "mcps_" → PAT, store JWT → Session / McpAccess by `typ`, provider JWT → JwtBearer by `iss`,
opaque → userinfo) → user provisioning (claims
enriched with the store user id / admin flag) → authorization → endpoints`.

### Authentication (`Auth` and `AuthProviders` sections)

| Setting | Meaning |
| --- | --- |
| `AuthProviders:<name>` | sign-in providers in Agentic's schema (`Type` = `FrontendOidc`, with the kind inferred from the name and authority, or explicitly `AzureAd`, `Duende`, `Keycloak`, `Oidc`, `Dev`). Each has `Enabled`, `DisplayName`, `Order`, `Authority` (or `TenantId` for Entra), `MetadataAddress`, `Audience`, `SpaClientId` (the SPA's public app), `ClientId` + `ClientSecret` (the backend's app, for the MCP OAuth callback), `Scopes`, `RolesClaim`, `AcceptedIssuers`, `UserInfoFallback`, `RequireHttpsMetadata` |
| `Auth:Providers:<name>` | legacy location of the same settings, still read (`AuthProviders` wins) |
| `Auth:AdminRoles` | role values granting administration (all providers) |
| `Auth:Mode` + top-level `Authority`/`ClientId`/… | legacy single provider: `Oidc` adds it as provider `oidc` and drops the dev issuer |

`AuthOptions.ResolveProviders` applies the per-type defaults (Entra authority from the tenant, Entra v1 issuer
accepted, `role` claim for Duende, …) and fails start-up on an incomplete provider. Each provider gets its own
JwtBearer scheme (`Jwt.<name>`); the `Store` policy scheme reads the token's `iss` (unvalidated) to pick the
scheme, which then validates signature, issuer, audience and lifetime. Opaque tokens are tried against the
`userinfo` endpoint of each provider allowing it. The SPA follows Agentic's flow: after the provider callback it posts the ID token to
`POST /api/auth/{provider}/token` (`ProviderTokenValidator` checks it against the provider's JWKS / dev key), and
`StoreSessionTokens` issues a store-signed session JWT (issuer `Store:PublicUrl`, audience `mcp-store-session`),
validated by the `Session` scheme, which loads the user by id. `/api/auth/config` lists the providers (the SPA builds one
`angular-auth-oidc-client` config per provider, redirect `/auth/callback/<provider>`).

MCP clients use the store's **OAuth 2.1 authorization server** (`/oauth/*`, section `OAuthServer`,
[docs/mcp-oauth.md](docs/mcp-oauth.md)): RFC 9728 metadata lists the store in `authorization_servers`. Clients
register (RFC 7591 or a client metadata document); the user picks a provider on the consent page, and
`IUpstreamIdentity` runs a confidential code flow at it (`ClientSecret`, `/oauth/callback`, no `resource`). The store
then issues RFC 9068 access tokens (`typ: at+jwt`) audience-bound to the called endpoint, with rotating refresh tokens.
`StoreSigningKey` signs both session and access tokens; the `Store` policy scheme routes a store-issued JWT by `typ`
to `Session` or `McpAccess`, which checks the audience against the request path and the grant against the database
(revocation and client blocking are immediate). Domain and application code live in `Application/OAuth`; the HTTP
surface lives in `Api/OAuth`.

JWKS are discovered and cached by `ConfigurationManager` (auto refresh on unknown `kid`). In `Dev` mode
the API validates against the in-process dev IdP key, so no HTTP round trip is needed (and tests work
inside `TestServer`).

### Data model

`UserEntity` (unique `Issuer`+`Subject`; Entra ID users by `oid`, its `sub` differs per app) · `ApiTokenEntity` · `CategoryEntity` · `ServerEntity` →
`ServerVersionEntity[]` · `ReviewEntity` (unique server+user) · `InstallEntity` (unique
user+target) · `SkillEntity` → `SkillVersionEntity[]` → `SkillFileEntity[]`. Collections (tags, env vars,
tools…) are JSON columns via value converters (portable across SQLite and PostgreSQL); tags are also
indexed in a `TagIndex` column (`|a|b|`) so tag filters translate to SQL `LIKE`. Gateway environment /
headers are stored encrypted with ASP.NET Core Data Protection.

Access: servers and skills carry a `Visibility` (public / private) and `ShareEntity` rows grant a user or a
store-managed `TeamEntity` (`TeamMemberEntity`) the `viewer` or `manager` role. `CatalogAccess` computes the
caller's `AccessLevel` (None < Viewer < Manager < Owner < Admin) and filters every read path; hidden entries
answer 404, never 403.

Remote connections: `ServerEntity.Connection` (JSON) says how the store authenticates to a remote server
(`none`, `api_key` shared or per user, `oauth_client_credentials` with the store's app or an own client,
`oauth_user`: act as each user with a `UserTokenMethod`: Entra OBO from the user's grant refresh token through
`IUpstreamIdentity`, RFC 8693 token exchange of the user's provider token, or a per-user authorization code + PKCE
run by `UserConnectionFlow`, chained into the store sign-in by `OAuthAuthorizationService` or started from the web app,
redirect URI `/oauth/upstream/callback`; legacy `oauth_on_behalf_of` reads as OBO); shared secrets live in
`ConnectionSecretsProtected`, each user's API key or tokens in `ServerCredentialEntity` (encrypted).
`ConnectionCredentials` resolves the headers (caching client-credentials tokens, refreshing user tokens) and the
gateway's `ConnectionCredentialHandler` adds them to every upstream request; per-user credentials get one
upstream session per user (`slug|userId`). `RemoteConnector` does RFC 9728 / 8414 discovery, RFC 7591
registration, token calls and MCP probes. `ServerToolsService` saves a server's live `tools/list` in its latest
version manifest. Remote servers go through `RemoteServerProbe`, with the same credentials as the gateway.
Packages go through `IGatewayRuntime.ListToolsAsync` and are only read once the gateway is enabled.

MCP authorization server: `OAuthClientEntity` (client id `mcpc_…` or a metadata document URL, kind
dynamic / metadata_document / manual, status active / pending / blocked, redirect URIs) → `OAuthGrantEntity`
(user + client + resource, encrypted provider refresh token, roles, revocation) → `OAuthRefreshTokenEntity`
(hashed, rotated); `OAuthAuthorizationCodeEntity` (hashed, single use, PKCE challenge).

Azure DevOps: `DevOpsConnectionEntity` holds a user's Entra OAuth tokens or PAT (encrypted);
`SkillEntity.Source` (JSON) records the organization / project / repository / branch / folder, last commit and
auto-update flag. `DevOpsService` imports a folder through the normal skill publish path and synchronises it
(manual sync, `DevOpsSyncWorker` every `AzureDevOps:SyncInterval`, or the service hook
`/api/devops/hooks/{secret}`); `AzureDevOpsClient` wraps the REST API 7.1 and is faked in tests.

## 4. MCP endpoint and skills extension

`/mcp` and `/gateway/{slug}/mcp` are served by the official C# SDK (`ModelContextProtocol.AspNetCore`)
in stateless Streamable HTTP mode (protocol revisions up to `2026-07-28`, both `initialize` and
`server/discover` clients). Both endpoints require the bearer policy; unauthenticated requests get `401`
with `resource_metadata="{PublicUrl}/.well-known/oauth-protected-resource/<path>"`.

The skills extension uses the SDK's extension hooks: `ServerCapabilities.Extensions` advertises
`{"io.modelcontextprotocol/skills": {"directoryRead": true}}` and `McpServerOptions.RequestHandlers`
registers `skills/list`, `skills/get` and `resources/directory/read`. `skill://<name>/<path>` is a
resource template served by the read-resource handler (SKILL.md → `text/markdown`, other files by
extension, binaries as blobs). Unknown skills / foreign schemes / non-directories → `-32602`.

For `/gateway/{slug}/mcp`, `HttpServerTransportOptions.ConfigureSessionOptions` (invoked per request in
stateless mode) swaps the store handlers for proxy handlers bound to the upstream `McpClient` held by
`GatewayManager` (singleton hosted service, one lazily started client per slug, evicted when the admin changes the
configuration, idle ones evicted after `Gateway:IdleTimeout`).

## 5. Marketplace

`MarketplaceBuilder` (Application) turns approved publications into plugins: remote MCP servers
(`type: "http"`/`"sse"`, server-side headers only for wrapped remotes behind the gateway), stdio servers
only when the gateway hosts them (`/gateway/<slug>/mcp`), and skill plugins (`skills/<name>/…`).
`/marketplace.json` uses archive sources (deterministic zips + `sha256`); the git repository uses
relative `./plugins/<name>` sources. `MarketplaceService` builds the repository tree; the fingerprint (SHA-256
of paths + bytes) is persisted next to the bare repo, so regeneration only happens on catalogue change.
`GitMarketplace` (Infrastructure) commits with `git` (temporary work tree) and bridges
`/marketplace.git/*` to `git http-backend` (CGI), giving clone/fetch over smart HTTP v2.

## 6. Frontend (`frontend/`)

Angular 21 standalone components, signals, new control flow, `provideHttpClient(withInterceptors)`,
lazy feature routes. `core/` (config, auth, api services, interceptors, guards, theme), `layout/`
(sidebar, header, shell), `shared/` (badges, code blocks, copy button, markdown, empty states),
`features/` (home, servers, skills, publish, dashboard, admin, connect, auth callback). Styling: Tailwind
+ Angular Material (dialogs, tabs, snack bars, menus) themed by the Agentic `design-system.css`.

## 7. Test map (Python → .NET)

| Python test | .NET test |
| --- | --- |
| `test_auth.py` | `Api.Tests/AuthTests.cs` (dev IdP, PKCE, DCR, PATs, OIDC settings), `Api.Tests/OAuthServerTests.cs` (store authorization server) |
| `test_servers.py` | `Api.Tests/ServersTests.cs`, `Api.Tests/MarketplaceTests.cs` (registry v0) |
| `test_skills.py` | `Application.Tests/SkillPackageParserTests.cs`, `Api.Tests/SkillsTests.cs` |
| `test_mcp.py` | `Api.Tests/McpEndpointTests.cs`, `Api.Tests/SkillsExtensionConformanceTests.cs` |
| `test_gateway.py` | `Api.Tests/GatewayTests.cs` (stdio + remote HTTP fixtures) |
| `test_marketplace.py`, `test_git_marketplace.py` | `Api.Tests/MarketplaceTests.cs`, `Api.Tests/GitMarketplaceTests.cs` |

## 8. Operational notes

- Bind and advertise `127.0.0.1` (API `http://127.0.0.1:5080`, SPA `http://127.0.0.1:4200`): on the
  maintainers' machine `localhost:8000` resolves to a Docker IPv6 listener.
- Migrations run at startup for dev/compose (`Database:MigrateOnStartup`); in multi-instance production
  run them as a one-shot job (`dotnet McpStore.Api.dll --migrate-only`).
- The gateway executes third-party packages: it is admin-only, processes inherit a minimal environment
  (`PATH`, `HOME`, …) plus the configured variables, and the container image ships `node`/`npx` and
  `uv`/`uvx`.
