# MCP Store features

MCP Store is a self-hosted, company-internal store for **MCP servers** and **Agent Skills**: teams publish them,
admins review them, and users connect them to VS Code, Claude Code and other MCP clients through one sign-in.
Details are in the [README](../README.md) and [ARCHITECTURE.md](../ARCHITECTURE.md).

## Catalogue and publishing

- **MCP servers**: remote (Streamable HTTP / SSE) or packages (`npx`, `uvx`, `docker`, `dnx`), with versions, README,
  tags, category, icon and license.
- **Agent Skills**: upload a `SKILL.md` and its files, or **import them from Azure DevOps** (Microsoft sign-in or a
  PAT), with automatic updates on a schedule or through a push webhook.
- **Bundled skills**: a server can carry skills, served on its gateway URL next to its tools.
- **Moderation**: new public entries wait for admin approval; admins approve, reject or block.
- **Visibility and sharing**: public or private entries, shared with users or teams as read-only or *can manage*.
  Admins manage teams. Hidden entries answer 404 everywhere.
- **Icons**: uploaded and checked (SVGs with scripts are rejected), stored in the database.
- **Tools tab**: lists a server's real tools, read from the running server.

## Sign-in and security

- **Any OIDC provider**: Microsoft Entra ID (v1 and v2 tokens), Duende IdentityServer, Keycloak… Roles come from the
  provider (`roles` claim) or from an `Auth:AdminUsers` list. A **development identity provider** exists for local
  work and tests.
- **OAuth 2.1 authorization server for MCP clients**: discovery (RFC 9728), dynamic client registration and client
  metadata documents, PKCE, single-use codes, refresh token rotation, audience binding. Admins approve, block or sign
  out client applications. See [mcp-oauth.md](mcp-oauth.md).
- **Personal access tokens** (`mcps_…`) for scripts.
- Entra users are identified by `oid`: one person has one account whatever app they signed in through.
- Secrets are encrypted (ASP.NET Core Data Protection), write-only in the API, and never logged.

## MCP endpoints

- **`/mcp`**: the store's own MCP server, with tools to search servers and skills, read skills and their files, and
  the **MCP Skills extension** (`skills/list`, `skills/get`, `skill://` resources).
- **`/mcp/saved`**: the same server, listing only the skills the user saved.
- MCP protocol revisions 2025 and 2026.

## Gateway (`/gateway/<slug>/mcp`)

- **Hosted stdio** (admins only): the store runs the package, one process per server, stopped when idle, with a
  minimal environment and encrypted variables.
- **Wrapped remote**: the store proxies a remote server; owners and managers can turn it on for their own servers.
- **How the store authenticates to the remote server**:

  | Mode | What it does |
  |---|---|
  | Open | No credentials |
  | API key | One shared key, or each user's own key |
  | OAuth service account | Client credentials, one identity for everyone |
  | OAuth, act as each user | Entra **On-Behalf-Of**, RFC 8693 token exchange, or a one-time authorization per user (tokens encrypted and refreshed) |

- **On-Behalf-Of from a client app's own Entra token**: a third-party app with its own registration calls the gateway
  with its token ([samples/GatewayClient](../samples/GatewayClient)). See [on-behalf-of.fr.md](on-behalf-of.fr.md).
- **Per-user headers** (a PAT, an organisation URL…): declared on the server version, set in each user's client, and
  forwarded per request, never stored. See [gateway-client-headers.md](gateway-client-headers.md).
- Every gateway call checks that the caller can see the server.

## Installing in clients

- **Ready-to-paste configurations** for VS Code (with password prompts), Claude Code, Claude Desktop and Cursor.
- **Plugin marketplace** for VS Code (`chat.plugins.marketplaces`) and Claude Code (`/plugin marketplace add`): a
  read-only git repository (`/marketplace.git`) and `/marketplace.json`. Remote-only: MCP plugins of type `http` /
  `sse` and skill plugins, never local commands.
- **VS Code MCP gallery feed** (`/vscode/v0.1/servers`).
- **MCP Registry v0 API** (`/v0/servers`), compatible with the official registry, so the store can serve as a private
  registry.

## Web app

- Catalogue with search; server and skill pages with Install, Authentication, Tools, Skills and Sharing tabs;
  publishing forms; a dashboard (saved skills, installs, access tokens).
- Administration: moderation, server gateways, teams, client applications.

## Operations

- **.NET 10** API (clean architecture) on **PostgreSQL** or SQLite, with migrations for both; **Angular 21** SPA.
- **Docker** image and docker-compose, health endpoints (`/health/live`, `/health/ready`), support for running behind a
  reverse proxy.
- **Diagnostics without secrets**: startup report of the sign-in configuration, On-Behalf-Of and token logs, gateway
  header logs.
- **Guides**: [mcp-oauth.md](mcp-oauth.md), [on-behalf-of.fr.md](on-behalf-of.fr.md),
  [on-behalf-of-troubleshooting.md](on-behalf-of-troubleshooting.md),
  [gateway-client-headers.md](gateway-client-headers.md), [gateway-debugging.md](gateway-debugging.md).
- **Tests**: backend integration tests with fakes (never real identity providers), Jest and Playwright for the
  frontend.
