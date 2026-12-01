# MCP Store

A self-hosted store for **Model Context Protocol servers** and **Agent Skills**: publish, review and
moderate them, browse a catalogue, connect any MCP client, and install everything from **VS Code** or
**Claude Code** through a plugin marketplace served as a git repository.

- **.NET 10** API (clean architecture, EF Core 10 on PostgreSQL or SQLite, MCP C# SDK)
- **Angular 21** SPA (standalone components, signals, Angular Material + Tailwind)
- **Any OAuth 2.0 / OIDC provider** (Microsoft Entra ID, Duende IdentityServer, Keycloak, …) — plus a
  built-in development issuer
- **Remote-first**: remote Streamable HTTP servers, stdio servers *hosted* by the store gateway, and
  remote servers *wrapped* by the gateway with server-side headers — all behind the store's OAuth
- **MCP Skills extension** (`io.modelcontextprotocol/skills`) on the store's own MCP endpoint
- **Registry v0 API** (`/v0/servers`) compatible with the official MCP registry

See [ARCHITECTURE.md](ARCHITECTURE.md) for the design and [AUTHENTICATION_SETUP.md](AUTHENTICATION_SETUP.md)
for identity provider recipes.

## Quick start

### Docker (PostgreSQL + API + UI)

```bash
docker compose up --build
```

- UI: <http://127.0.0.1:4200> — sign in with `admin`/`admin`, `alice`/`alice` or `bob`/`bob`
- API: <http://127.0.0.1:5080> — OpenAPI explorer at `/docs`

### Local development

Requirements: .NET SDK 10, Node 24 + npm, git. Optional: `npx` and `uvx` for gateway-hosted stdio servers.

```bash
cd backend && dotnet run --project src/McpStore.Api
```

```bash
cd frontend && npm ci && npm start
```

Local secrets (Entra IDs, admin e-mail, Azure DevOps client secret) go in
`backend/src/McpStore.Api/appsettings.Development.json`, which is git-ignored: start from
`appsettings.Development.example.json`. Without it the store runs with the development sign-in only.

The API listens on `http://127.0.0.1:5080` (SQLite database and data under `backend/src/McpStore.Api/data`),
the UI on `http://127.0.0.1:4200`. Demo data is seeded on first start.

> Use `127.0.0.1`, not `localhost`: some machines resolve `localhost` to an IPv6 listener of another
> process.

### Tests

```bash
cd backend && dotnet test
```

```bash
cd frontend && npm test && npm run build
```

```bash
cd frontend && npm run e2e
```

The end-to-end smoke test (Playwright) expects the API on `127.0.0.1:5080` with the dev identity provider.
Set `MCP_STORE_VALIDATE_WITH_CLAUDE=1` to also run `claude plugin validate` on a fresh clone of the
marketplace during `dotnet test`.

## Configuration

Every setting can be given in `appsettings.json` or as an environment variable (`Section__Key`).

| Variable | Default | Description |
| --- | --- | --- |
| `Store__PublicUrl` | `http://127.0.0.1:5080` | Public base URL of the API (MCP, gateway, marketplace and OAuth URLs are built from it) |
| `Store__FrontendUrl` | `http://127.0.0.1:4200` | Public URL of the UI |
| `Store__AppName` | `MCP Store` | Display name (marketplace owner, MCP server info) |
| `Store__MarketplaceName` | `mcp-store` | Marketplace `name` in `marketplace.json` |
| `Store__RequireModeration` | `true` | New publications wait for admin approval |
| `Store__DataDirectory` | `./data` | Marketplace git repository, dev IdP key, SQLite database |
| `Store__SeedDemoData` | `true` | Seed categories, servers and skills into an empty database |
| `Store__MaxSkillFileBytes` / `Store__MaxSkillTotalBytes` | `524288` / `5242880` | Skill upload limits |
| `Database__Provider` | `Sqlite` | `Sqlite` or `Postgres` |
| `Database__MigrateOnStartup` | `true` | Apply EF Core migrations at start-up (`--migrate-only` runs them and exits) |
| `ConnectionStrings__Store` | `Data Source={DataDirectory}/mcp-store.db` | Database connection string |
| `Auth__Providers__AzureAd__Enabled`, `__TenantId`, `__ClientId` | `false` | "Continue with Microsoft" (Entra ID) — see [AUTHENTICATION_SETUP.md](AUTHENTICATION_SETUP.md) |
| `Auth__Providers__Duende__Enabled`, `__Authority`, `__ClientId` | `false`, `https://localhost:5001`, `spa` | "Continue with Duende IdentityServer" |
| `Auth__Providers__Dev__Enabled` | `true` | Built-in development issuer (local only — disable in production) |
| `Auth__AdminRoles__0` | `admin`, `mcp-store-admin`, `MCPStore.Admin` | Role values granting administration |
| `Cors__AllowedOrigins__0` | `http://127.0.0.1:4200` | Allowed browser origins |
| `RateLimiting__PermitPerMinute` | `600` | Requests per minute per IP |
| `Gateway__IdleTimeout` | `00:30:00` | Stop idle hosted servers after this delay |
| `Gateway__StartTimeout` | `00:02:00` | Max time to start an upstream (first `npx`/`uvx` download) |
| `Serilog__MinimumLevel__Default` | `Information` | Log level |

Docker Compose additionally reads `POSTGRES_PASSWORD`, `STORE_PUBLIC_URL`, `STORE_FRONTEND_URL`,
`STORE_SEED_DEMO_DATA`, `AUTH_DEV_ENABLED`, `AZURE_AD_ENABLED`, `AZURE_AD_TENANT_ID`, `AZURE_AD_CLIENT_ID`,
`AZURE_AD_AUDIENCE`, `AZURE_AD_SCOPES`, `DUENDE_ENABLED`, `DUENDE_AUTHORITY`, `DUENDE_CLIENT_ID`, `DUENDE_AUDIENCE`,
`DUENDE_SCOPES`.

### Sign-in providers (summary)

The login page shows one button per enabled provider (Agentic style). The SPA runs Authorization Code + PKCE
at that provider, then trades the provider's ID token for a store session token at
`POST /api/auth/<provider>/token` — no password is ever typed into the store. Several providers can be enabled
at once; `Auth__AdminUsers__0=<email>` bootstraps the first administrator.

| Provider (`Auth:Providers:<name>`) | Key settings | Default scopes |
| --- | --- | --- |
| `AzureAd` (Microsoft Entra ID) | `TenantId`, `ClientId` (SPA registration) | `openid profile email` |
| `Duende` (Duende IdentityServer / TheIdServer) | `Authority`, `ClientId`, `Audience` | `openid profile email offline_access theidservertokenapi` |
| any name with `Type=Keycloak` / `Oidc` | `Authority`, `ClientId`, `Audience` | `openid profile email` |

The whole SPA sits behind a full-screen login page (Agentic behaviour). Register the redirect URI
`{FrontendUrl}/auth/callback/<provider>` (e.g. `/auth/callback/azuread`, `/auth/callback/duende`) at each provider, or set `Auth:Providers:<name>:RedirectUri` to the URI already registered (exact case). Full steps in
[AUTHENTICATION_SETUP.md](AUTHENTICATION_SETUP.md).

## Connecting MCP clients

| Endpoint | What it is |
| --- | --- |
| `{PublicUrl}/mcp` | The store's own MCP server: `search_servers`, `get_server`, `search_skills`, `get_skill`, `read_skill_file` tools and the Skills extension (`skills/list`, `skills/get`, `skill://` resources) |
| `{PublicUrl}/gateway/<slug>/mcp` | A catalogue server through the store gateway |

Both require a bearer token. MCP clients discover the authorization server automatically (RFC 9728
protected-resource metadata) and, with the dev IdP, register themselves (dynamic client registration).
Otherwise use a personal access token (`mcps_…`, *Dashboard → Access tokens*):

```bash
claude mcp add --transport http mcp-store http://127.0.0.1:5080/mcp
```

Each server page in the UI shows ready-to-paste configurations for Claude Code, Claude Desktop, VS Code
and Cursor.

## Gateway

Admins can enable the gateway per server (*Admin → server → Gateway*):

- **Hosted stdio**: the store launches the package (`npx`, `uvx`, `docker`, `dnx`) on first use, keeps one
  process per server, and stops it after `Gateway__IdleTimeout`. Configured environment variables
  (API keys…) are encrypted with ASP.NET Core Data Protection and never leave the server.
- **Wrapped remote**: the store forwards to the remote URL and adds configured headers server-side
  (e.g. `X-API-Key`), so clients only need a store token.

Either way, clients use `http://127.0.0.1:5080/gateway/<slug>/mcp` with their store OAuth token:

```bash
curl -s http://127.0.0.1:5080/gateway/io-github-modelcontextprotocol-time/mcp \
  -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -H "Accept: application/json, text/event-stream" -H "MCP-Protocol-Version: 2025-06-18" \
  -d '{"jsonrpc":"2.0","id":1,"method":"tools/list"}'
```

The gateway executes third-party code: only admins can enable hosted stdio servers, processes get a minimal
environment, and the Docker image ships `node`/`npx`, `uv`/`uvx` and `git` only. Owners and managers can proxy
their *remote* servers (no code runs in the store) from the *Connection* tab; the proxy only serves callers who
can see the server.

## Visibility, sharing and teams

Every server and skill is **public** (listed for everyone once approved) or **private** (owner, shares and
admins only; private entries skip moderation, going public sends them back to review). Owners share an entry
with a user or a team as **read-only** or **can manage** (edit, publish versions, share) from its *Sharing* tab;
admins manage teams in *Administration → Teams* and always see everything.

## Remote server connections

Owners and managers of a remote (Streamable HTTP / SSE) server configure how the store authenticates to it in
the server's *Connection* tab:

| Mode | What happens |
| --- | --- |
| Open | No credentials. |
| API key | A header (`Authorization: Bearer …`, `X-API-Key`, …) with a key shared by the store, or entered by each user. |
| OAuth – service account | Client credentials grant with the store's client id / secret. |
| OAuth – each user | Each user clicks *Connect my account* (authorization code + PKCE, RFC 8707 `resource`). *Detect from the server* reads RFC 9728 / RFC 8414 metadata and can register a client (RFC 7591). Register `http(s)://<web origin>/connections/callback` as redirect URI. |

With *Expose through the store proxy*, clients use `/gateway/<slug>/mcp` with their store token and the store
adds the credential (the caller's own one for per-user modes). *Test connection* opens an MCP session with
your credentials and lists the tools. Secrets are write-only and encrypted with Data Protection.

## Skills from Azure DevOps

*Publish → Agent skill → Azure DevOps* connects your account (**Connect with Microsoft**, or a personal access
token with *Code (Read)* as fallback), lets you pick organization / project / repository / branch, finds the
folders that contain a `SKILL.md` and imports them. With auto-update on, the store checks the folder every
`AzureDevOps__SyncInterval` (default 15 min) and publishes a new version on change (the SKILL.md `version`, or
the next patch version). Managers can *Sync now* or turn auto-update off on the skill page.

Configuration (`AzureDevOps` section): `ClientId` / `TenantId` default to `Auth:Providers:AzureAd`;
`ClientSecret` enables the Microsoft sign-in (keep it in the git-ignored `appsettings.Development.json` locally, a vault in production); `RedirectUri` defaults to
`{Store:PublicUrl}/api/devops/oauth/callback` and must be registered on the Entra app as a **Web** redirect URI;
`WebhookSecret` enables the Azure DevOps service hook *Code pushed* →
`POST {PublicUrl}/api/devops/hooks/<WebhookSecret>` for immediate updates.

## VS Code and Claude Code marketplace

The store publishes its catalogue as a **plugin marketplace**:

- `http://127.0.0.1:5080/marketplace.git` — read-only git repository (smart HTTP), rebuilt automatically
  when the catalogue changes. Plugins use relative sources (`./plugins/<name>`).
- `http://127.0.0.1:5080/marketplace.json` — the same marketplace with zip archive sources (+ `sha256`).

It contains only what works without local installs: **MCP plugins of `type: "http"`** (remote servers
and gateway-hosted servers) and **skill plugins** (`skills/<name>/SKILL.md` + files). stdio-only servers
appear once an admin enables the gateway for them.

### Claude Code

```bash
claude plugin marketplace add http://127.0.0.1:5080/marketplace.git
```

```bash
claude plugin install skill-pdf-processing@mcp-store
```

A local clone also works (`claude plugin marketplace add /path/to/clone`), and every clone passes
`claude plugin validate`.

### VS Code (Copilot agent plugins)

Add the marketplace to the `chat.plugins.marketplaces` setting. VS Code accepts `owner/repo`, `https://…
.git` URLs and `file:///` URIs. For a store served over plain HTTP on your machine, point it at the
store's repository on disk (shown in the UI under *Connect → VS Code* and by `GET /api/marketplace/info`):

```jsonc
// settings.json
"chat.plugins.marketplaces": [
  "file:///absolute/path/to/backend/src/McpStore.Api/data/marketplace.git"
]
```

or at a clone of it:

```bash
git clone http://127.0.0.1:5080/marketplace.git ~/mcp-store-marketplace
```

```jsonc
"chat.plugins.marketplaces": ["file:///Users/<you>/mcp-store-marketplace"]
```

Behind HTTPS, use the URL directly: `"https://store.example.com/marketplace.git"`.

## Registry API

`GET /v0/servers?search=&limit=&cursor=`, `GET /v0/servers/{name}/versions`,
`GET /v0/servers/{name}/versions/{version|latest}` — the official MCP registry v0 shape (`server.json`
documents with `_meta["io.modelcontextprotocol.registry/official"]`), so registry-aware clients can use
the store as a private registry.

## Repository layout

```
backend/    .NET 10 solution (Domain, Application, Infrastructure, Api + tests)
frontend/   Angular 21 SPA (Jest unit tests, Playwright e2e)
docker-compose.yml, .github/workflows/ci.yml
```

## Production checklist

- Enable your provider(s) (`Auth__Providers__AzureAd__*` / `Auth__Providers__Duende__*`) and set
  `Auth__Providers__Dev__Enabled=false`; HTTPS everywhere (`Store__PublicUrl`, `Store__FrontendUrl`).
- PostgreSQL; run migrations as a job (`dotnet McpStore.Api.dll --migrate-only`) with
  `Database__MigrateOnStartup=false` when running several instances.
- Data Protection keys are stored in the database (table `DataProtectionKeys`) so every instance can
  decrypt gateway secrets; back the database up.
- Persist `Store__DataDirectory` (marketplace repository is rebuilt from the database if lost).
- Set `Store__SeedDemoData=false`.
- The tests use FluentAssertions 8, which requires a commercial license for commercial use.
