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

Requirements: .NET SDK 10, Node 24 + npm, git, PostgreSQL (or Docker). Optional: `npx` and `uvx` for gateway-hosted stdio servers.

PostgreSQL is the default database. Start one locally (published on `127.0.0.1:5432`):

```bash
docker compose up -d db
```

```bash
cd backend && dotnet run --project src/McpStore.Api
```

```bash
cd frontend && npm ci && npm start
```

Local secrets (Entra IDs, admin e-mail, Azure DevOps client secret) go in
`backend/src/McpStore.Api/appsettings.Development.json`, which is git-ignored: start from
`appsettings.Development.example.json`, which also holds the local `ConnectionStrings:Store`. Without any provider enabled
the store falls back to the development sign-in.

The API listens on `http://127.0.0.1:5080` (data under `backend/src/McpStore.Api/data`), the UI on
`http://127.0.0.1:4200`. A new store has no users, servers or skills. It gets a built-in set of categories (Architecture, Developer Tools,
Testing & Quality, Data & Databases, Cloud & DevOps, Monitoring & Observability, Security & Identity, AI & Search,
Documentation, Project Management, Productivity, Communication, APIs & Integrations, Finance), listed in
`backend/src/McpStore.Application/Catalog/DefaultCategories.cs`. They are created on the first start only (when the
store has no categories), so categories you later rename or remove stay that way.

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
| `Store__IconBaseUrl` | `Store__PublicUrl` | Base URL of icon links. VS Code only loads `https` images: in local dev the API also listens on `https://127.0.0.1:5443` (trusted dev cert) and icons use it |
| `Store__AppName` | `MCP Store` | Display name (marketplace owner, MCP server info) |
| `Store__MarketplaceName` | `mcp-store` | Marketplace `name` in `marketplace.json` |
| `Store__Organization` | marketplace name | Organization in suggested server names: `io.<organization>.mcp/<slug>` |
| `Store__RequireModeration` | `true` | New publications wait for admin approval |
| `Store__DataDirectory` | `./data` | Marketplace git repository, dev IdP key (and the SQLite database when used) |
| `Store__MaxSkillFileBytes` / `Store__MaxSkillTotalBytes` | `524288` / `20971520` | Skill upload limits |
| `Database__Provider` | `Postgres` | `Postgres` or `Sqlite` (tests, quick tries) |
| `Database__MigrateOnStartup` | `true` | Apply EF Core migrations at start-up (`--migrate-only` runs them and exits) |
| `ConnectionStrings__Store` | — (required for Postgres) | e.g. `Host=127.0.0.1;Port=5432;Database=mcpstore;Username=mcpstore;Password=…`. SQLite defaults to `{DataDirectory}/mcp-store.db` |
| `AuthProviders__AzureAd__Enabled`, `__TenantId`, `__SpaClientId`, `__ClientId`, `__ClientSecret` | `false` | "Continue with Microsoft" (Entra ID) — see [AUTHENTICATION_SETUP.md](AUTHENTICATION_SETUP.md) |
| `AuthProviders__Duende__Enabled`, `__Authority`, `__SpaClientId` | `false`, `https://127.0.0.1:5001`, `spa` | "Continue with Duende IdentityServer" |
| `AuthProviders__Dev__Enabled` | `false` | Built-in development issuer (local only). Also used when no other provider is enabled |
| `Auth__AdminRoles__0` | `admin`, `mcp-store-admin`, `MCPStore.Admin` | Role values granting administration |
| `Cors__AllowedOrigins__0` | `http://127.0.0.1:4200` | Allowed browser origins |
| `RateLimiting__PermitPerMinute` | `600` | Requests per minute per IP |
| `Gateway__IdleTimeout` | `00:30:00` | Stop idle hosted servers after this delay |
| `Gateway__StartTimeout` | `00:02:00` | Max time to start an upstream (first `npx`/`uvx` download) |
| `Serilog__MinimumLevel__Default` | `Information` | Log level |

Docker Compose additionally reads `POSTGRES_PASSWORD`, `STORE_PUBLIC_URL`, `STORE_FRONTEND_URL`,
`AUTH_DEV_ENABLED`, `AZURE_AD_ENABLED`, `AZURE_AD_TENANT_ID`, `AZURE_AD_CLIENT_ID`,
`AZURE_AD_AUDIENCE`, `AZURE_AD_SCOPES`, `DUENDE_ENABLED`, `DUENDE_AUTHORITY`, `DUENDE_CLIENT_ID`, `DUENDE_AUDIENCE`,
`DUENDE_SCOPES`.

### Sign-in providers (summary)

The login page shows one button per enabled provider (Agentic style). The SPA runs Authorization Code + PKCE
at that provider, then trades the provider's ID token for a store session token at
`POST /api/auth/<provider>/token` — no password is ever typed into the store. Several providers can be enabled
at once; `Auth__AdminUsers__0=<email>` bootstraps the first administrator.

| Provider (`AuthProviders:<name>`) | Key settings | Default scopes |
| --- | --- | --- |
| `AzureAd` (Microsoft Entra ID) | `TenantId`, `SpaClientId` (SPA app), `ClientId` + `ClientSecret` (backend app) | `openid profile email` |
| `Duende` (Duende IdentityServer / TheIdServer) | `Authority`, `SpaClientId`, `Audience` | `openid profile email offline_access theidservertokenapi` |
| any other name (`Type=FrontendOidc`, or explicitly `Keycloak` / `Oidc`) | `Authority`, `SpaClientId`, `Audience` | `openid profile email` |

The whole SPA sits behind a full-screen login page (Agentic behaviour). Register the redirect URI
`{FrontendUrl}/auth/callback/<provider>` (e.g. `/auth/callback/AzureAd`, `/auth/callback/Duende`) at each provider, or set `AuthProviders:<name>:RedirectUri` to the URI already registered (exact case). Full steps in
[AUTHENTICATION_SETUP.md](AUTHENTICATION_SETUP.md).

The config uses Agentic's schema. The SPA reads its providers from `GET /api/auth/config`
(`{ providers: [{ name, type: "FrontendOidc", authority, clientId, scopes, tenantId }] }`). Its own
`assets/config.json` is `{ "production": false, "apiUrl": "http://127.0.0.1:5080/api" }`; in Docker, set it with `API_URL`.

## Connecting MCP clients

| Endpoint | What it is |
| --- | --- |
| `{PublicUrl}/mcp` | The store's own MCP server: `search_servers`, `get_server`, `search_skills`, `get_skill`, `read_skill_file` tools and the Skills extension (`skills/list`, `skills/get`, `skill://` resources) |
| `{PublicUrl}/gateway/<slug>/mcp` | A catalogue server through the store gateway |

Both require a bearer token. The store is the **OAuth 2.1 authorization server** of its MCP endpoints: clients
discover it (RFC 9728), register themselves (dynamic registration or client metadata documents), and users
sign in through the configured provider (Entra ID, Duende, …), which stays the source of truth for identities and
roles. Administrators approve, block and sign out client applications in *Admin → Applications*, and only one app
registration is needed at each provider (Web redirect URI `{PublicUrl}/oauth/callback` plus a client secret).
See [docs/mcp-oauth.md](docs/mcp-oauth.md). Scripts can use a personal access token (`mcps_…`,
*Dashboard → Access tokens*) instead:

```bash
claude mcp add --transport http mcp-store http://127.0.0.1:5080/mcp
```

Each server page in the UI shows ready-to-paste configurations for Claude Code, Claude Desktop, VS Code
and Cursor. Its *Authentication* tab explains both hops (client → store sign-in, store → server connection).
Its *Tools* tab lists the server's real tools: owners and managers read them from the running server
(`POST /api/servers/{slug}/tools/discover`). Remote servers are called with the store's connection credentials,
and packages through the gateway. This runs automatically the first time the list is empty.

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
their *remote* servers (no code runs in the store) from the *Authentication* tab; the proxy only serves callers who
can see the server.

## Visibility, sharing and teams

Every server and skill is **public** (listed for everyone once approved) or **private** (owner, shares and
admins only; private entries skip moderation, going public sends them back to review). Owners share an entry
with a user or a team as **read-only** or **can manage** (edit, publish versions, share) from its *Sharing* tab;
admins manage teams in *Administration → Teams* and always see everything.

## Icons

Servers and skills can carry an uploaded icon (PNG, JPEG, WebP or SVG, 256 KB max): pick it when publishing, or
use the upload button on the icon of a server / skill page (owner, managers, admins).

- `PUT /api/servers/{slug}/icon`, `PUT /api/skills/{name}/icon` (multipart `file`), `DELETE` on the same paths.
- The format is detected from the bytes; SVG icons with scripts, event handlers or embedded documents are rejected
  and every icon is served with `nosniff` and a sandboxing `Content-Security-Policy`.
- Icons are stored in the database (`catalog_icons`) and served at `GET /api/icons/{id}`. The id is random and
  changes on each upload, so the URL is only known through the (access-filtered) catalogue and is cached forever.
- `icon_url` in server / skill responses points to the uploaded icon (servers fall back to their icon URL), and
  `server.json` / the registry feeds expose it as `icons[].src`, which VS Code's MCP gallery displays.

## Remote server connections

Owners and managers of a remote (Streamable HTTP / SSE) server configure how the store authenticates to it in
the server's *Authentication* tab (step 2, the store connection):

| Mode | What happens |
| --- | --- |
| Open | No credentials. |
| API key | A header (`Authorization: Bearer …`, `X-API-Key`, …) with a key shared by the store, or entered by each user. |
| OAuth – service account | Client credentials grant, one identity for everyone. By default the store's own application (the `ClientId` / `ClientSecret` of the first `AuthProviders` entry that has a secret) with the scope you enter (`api://<mcp-app>/.default`); tick *Use my own client* to give another token endpoint, client id and secret. |
| OAuth – act as each user | Each user's own identity reaches the server. The store picks how it gets each user's token (the tab shows it, e.g. *Users: On-Behalf-Of, no extra step* or *Users: authorization once*): see below. |

Acting as each user uses one of three methods. *Automatic* picks On-Behalf-Of for Entra ID endpoints (or none) and a
per-user authorization otherwise; *Detect from the server* can also suggest token exchange.

| Method | When | What users do |
| --- | --- | --- |
| On-Behalf-Of | Microsoft Entra ID in the store's own tenant. | Nothing. The gateway takes the user's Entra ID sign-in at the store (the provider refresh token of their MCP client grant, or of their website sign-in), gets a token for the store's API and exchanges it (`jwt-bearer`, `requested_token_use=on_behalf_of`) for the server's scope, e.g. `api://<mcp-app>/.default`. In Azure, give the store's backend app (`ClientId`, not the browser's `SpaClientId`) the delegated permission on the MCP app and grant admin consent. Try it with [samples/EntraMcpServer](samples/EntraMcpServer/README.md). |
| Token exchange | An authorization server that supports RFC 8693 and trusts the store's sign-in provider. | Nothing. The user's current token at the store's provider is exchanged at the server's token endpoint, with the client id / secret that authorization server gave the store. |
| Authorization once | Any other OAuth authorization server (its own client id and secret, not the store's). | Authorize once per server: during the store sign-in from their MCP client (the store chains the server's authorization right after the user signs in, then goes back to the client), or with **Connect my account** on the server page. |

On-Behalf-Of and token exchange also work from the website (**Test connection**) without an MCP client: when a user
signs in to the website, the store's backend app exchanges the browser's access token once (On-Behalf-Of) for a refresh
token of its own, stored encrypted per user and provider and removed at sign-out. This needs separate browser and backend
apps (`SpaClientId` / `ClientId` with `ClientSecret`) and the backend's API scope in `Scopes`, so that the browser's token
is issued for the backend. A stored sign-in the provider no longer renews (expired, revoked, or obtained by another app)
asks the user to sign in again; MCP clients get a `401` and sign in again by themselves.

A client app with its own registration can also call the gateway directly with its own Entra ID token: give it the
delegated permission on the store's backend API (e.g. `api://<backend app>/<its scope>`, with consent, or list it in
the backend app's *Authorized client applications*) and have it request that scope, so the token's audience is the
backend app (`Audience`). The gateway then uses that token itself as the On-Behalf-Of assertion, for that request only
(never stored or logged), so the user needs no MCP client grant or website sign-in. Tokens for another audience fall
back to the stored sign-ins. Try it with [samples/GatewayClient](samples/GatewayClient/README.md). Summary of the On-Behalf-Of
setup (Azure apps, `appsettings`, database, API), in French: [docs/on-behalf-of.fr.md](docs/on-behalf-of.fr.md).
When it does not work in a tenant: [docs/on-behalf-of-troubleshooting.md](docs/on-behalf-of-troubleshooting.md)
(diagnostic logs, configuration, app registrations, `AADSTS` codes, network). Entra ID v1 and v2 access tokens are
both accepted: v2 tokens carry the backend app id (`Audience`), v1 tokens its Application ID URI (`api://<ClientId>`
is accepted automatically, a custom one goes in `AuthProviders:AzureAd:AcceptedAudiences`).

For the per-user authorization, register the store at the server's authorization server with the redirect URI
`{PublicUrl}/oauth/upstream/callback` (shown in the tab) and enter the client id (and secret, if any); without a
client id the store registers itself through the server's registration endpoint (RFC 7591). The flow uses PKCE and
the RFC 8707 `resource` (never sent to Entra ID). Each user's tokens are stored encrypted, refreshed shortly before
they expire, never returned by the API or logged; the server page shows *Connected as …* and **Disconnect**. A user
who has not connected yet (for example, their MCP client signed in before the server needed it) gets a `401`
challenge from the gateway, and the store refuses to refresh that client's token, so the client signs in again and the
server's authorization is chained into that sign-in. A token the server's authorization server revokes is forgotten
the same way. Callers with a personal access token cannot sign in again: they get a `409` with a link to the server
page and use **Connect my account**. On-Behalf-Of and token exchange need
an organization sign-in (MCP client, website, or for On-Behalf-Of the caller's own Entra ID token for the store's API):
personal access tokens cannot be exchanged. Connections saved with the
former `oauth_on_behalf_of` mode keep working as acting as each user with On-Behalf-Of.

*Detect from the server* suggests the mode: it reads RFC 9728 / RFC 8414 metadata and, for servers that skip it,
the `WWW-Authenticate` challenge (`authorization_uri`, `resource_id`, `scope`, as sent by Entra ID / App Service
authentication). Entra ID of the store's tenant suggests On-Behalf-Of; `grant_types_supported` with token exchange
and an issuer the store trusts suggests token exchange; any other authorization server suggests the per-user
authorization; a service account is suggested only when the server offers nothing else for users.

Skills bundled with a server (its latest version's `bundled_skills`) are served on its gateway URL too: the Skills
extension (`skills/list`, `skills/get`, `resources/directory/read`) and `skill://<name>/…` resources next to the
upstream's own resources, plus a note in the server instructions. One URL gives the agent the tools and the
instructions to use them; the store's `/mcp` endpoint still serves the whole skill catalogue.
Headers a remote server needs from each user (a PAT, an organization…) are declared by name on its version
(`headers`). Behind the gateway, each user sets the values in their own MCP client and the gateway forwards those
declared headers to the server, in a per-user upstream session; the store never stores them. The upstream
`Authorization` is sent by the client as `X-Upstream-Authorization` (the store's sign-in uses `Authorization`), and
values the store provides (admin gateway headers, the connection's key or token) win. The Install tab's
configurations include them (VS Code prompts for each one as a password input). Marketplace plugins cannot prompt,
so they read each header from an environment variable named after it (`X-PAT` → `${X_PAT}`).

When a declared header does not reach the server, check, in order:

1. it is declared on the server's **latest** version, under the exact name the client sends;
2. the store does not provide it itself (an admin gateway header or an API-key connection with the same name: the
   store's value wins and the client's header is not even asked for);
3. the client sends it: the Install tab's VS Code config prompts for it, a marketplace plugin needs the environment
   variable set before VS Code / Claude Code starts, and a hand-written config must use the same name;
4. nothing in front of the store drops it: nginx (and the NGINX ingress controller) silently drops headers with an
   underscore (`X_PAT`) unless `underscores_in_headers on` (`enable-underscores-in-headers: "true"`), and some
   gateways (Application Gateway rewrite rules, API Management policies, WAFs) strip unknown headers.

The API logs a warning naming the declared headers a caller did not send (`Gateway <slug>: caller … did not send the
declared header(s) …`, names only, never values); with `McpStore.Api.Mcp.Gateway` at `Debug` it also logs the
headers it forwards.

Owners and managers change the list in place from the server's **Skills** tab (`PUT /api/servers/{slug}/skills`),
without publishing a new version. VS Code (1.147+) lists them as `/` commands once `chat.agentHost.mcpSkills.enabled`
is on.

The store endpoint `/mcp` lists every skill the signed-in user can see. `/mcp/saved` is the same server, but it
lists only the skills that user saved with **Save** (the Dashboard's Saved tab), so saving or removing a skill
chooses what the agent loads. It is a separate OAuth resource, so the client signs in to it once. The Connect page
switches between the two endpoints. Only the list is limited: `search_skills`, `skills/get` and `resources/read` still
reach every skill the user can see. Skill results are marked `cacheScope: "private"` (they depend on the user);
`/mcp/saved` results stay fresh for one minute, `/mcp` for five.

With *Expose through the store proxy*, clients use `/gateway/<slug>/mcp` with their store token and the store
adds the credential (the caller's own key, or their own token when the store acts as each user). *Test connection* opens an MCP session with
your credentials and lists the tools. Secrets are write-only and encrypted with Data Protection.

The connection is also the source of truth for the server's declared authentication (badge, filter,
`server.json` `_meta`): saving it sets `auth_type` to `none`, `api_key` or `oauth2` (with the resource and scopes).
Package servers have no connection: they are `api_key` when a variable is marked secret, `none` otherwise.

## Skills from Azure DevOps

*Publish → Agent skill → Azure DevOps* connects your account (**Connect with Microsoft**, or a personal access
token with *Code (Read)* as fallback), lets you pick organization / project / repository / branch, finds the
folders that contain a `SKILL.md` and imports them. With auto-update on, the store checks the folder every
`AzureDevOps__SyncInterval` (default 15 min) and publishes a new version on change (the SKILL.md `version`, or
the next patch version). Managers can *Sync now* or turn auto-update off on the skill page.

Configuration (`AzureDevOps` section): `ClientId` / `TenantId` default to `AuthProviders:AzureAd`;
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

Both kinds are plugins, so each entry carries a kind marker: the description starts with `MCP server · ` or
`Skill · ` (clients list name + description), the display name with `MCP · ` or `Skill · `, the first
tag / keyword is `mcp-server` or `skill`, and `metadata.kind` holds the same value.
Skill plugin names are prefixed `skill-` and use the `skills` category.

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

### MCP servers in VS Code's MCP gallery

Plugin marketplaces are listed as *plugins*. To have the store's servers listed as **MCP server** in VS Code's
*Browse customizations* (source *MCP Gallery*), point the gallery at the store's remote-only feed:

```jsonc
"chat.mcp.gallery.enabled": true,
"chat.mcp.gallery.serviceUrl": "https://127.0.0.1:5443/vscode"
```

The URL must be **https**: VS Code fetches the gallery from its window, whose CSP only allows `connect-src https:`
(an `http://` URL fails with "Failed to fetch" before reaching the store). Locally, trust the dev certificate
(`dotnet dev-certs https --trust`) and use the API's https endpoint (`https://127.0.0.1:5443`). The feed answers
cross-origin `GET`s from any origin, without credentials.

VS Code installs gallery servers from Node processes (agent host), which ignore the macOS keychain and only
accept `NODE_EXTRA_CA_CERTS` roots that are real CAs — the self-signed ASP.NET dev certificate (`CA:FALSE`) is
rejected (`UNABLE_TO_VERIFY_LEAF_SIGNATURE`). Use an [mkcert](https://github.com/FiloSottile/mkcert) certificate
for the https endpoint instead:

```bash
mkcert -install                       # trusts the mkcert CA in the keychain (VS Code window, browsers)
mkdir -p ~/.aspnet/https/mcp-store && cd ~/.aspnet/https/mcp-store
mkcert -cert-file cert.pem -key-file key.pem 127.0.0.1 localhost ::1
launchctl setenv NODE_EXTRA_CA_CERTS "$(mkcert -CAROOT)/rootCA.pem"   # VS Code's Node processes, until log-out
```

then set `Kestrel:Certificates:Default:Path` / `KeyPath` to `cert.pem` / `key.pem` in
`appsettings.Development.json`, restart the API and quit VS Code completely (⌘Q) before reopening it.

VS Code calls `GET /vscode/v0.1/servers` (registry v0.1 shape). The feed lists public servers reachable over HTTP
(their own Streamable HTTP / SSE endpoint or the store gateway) and never includes stdio `packages`, so VS Code
never installs or runs anything locally.

## Registry API

`GET /v0/servers?search=&limit=&cursor=`, `GET /v0/servers/{name}/versions`,
`GET /v0/servers/{name}/versions/{version|latest}` — the official MCP registry v0 shape (`server.json`
documents with `_meta["io.modelcontextprotocol.registry/official"]`), so registry-aware clients can use
the store as a private registry.

## Repository layout

```
backend/    .NET 10 solution (Domain, Application, Infrastructure, Api + tests)
frontend/   Angular 21 SPA (Jest unit tests, Playwright e2e)
samples/    EntraMcpServer: remote MCP server protected by Entra ID, to try On-Behalf-Of through the gateway
            GatewayClient: client app with its own Entra ID registration, calls the gateway with its own token
docker-compose.yml, .github/workflows/ci.yml
```

## Production checklist

- Enable your provider(s) (`AuthProviders__AzureAd__*` / `AuthProviders__Duende__*`) and
  leave `AuthProviders__Dev__Enabled` unset (off); HTTPS everywhere (`Store__PublicUrl`, `Store__FrontendUrl`).
- PostgreSQL; run migrations as a job (`dotnet McpStore.Api.dll --migrate-only`) with
  `Database__MigrateOnStartup=false` when running several instances.
- Data Protection keys are stored in the database (table `DataProtectionKeys`) so every instance can
  decrypt gateway secrets; back the database up.
- Persist `Store__DataDirectory` (marketplace repository is rebuilt from the database if lost).
- The tests use FluentAssertions 8, which requires a commercial license for commercial use.
