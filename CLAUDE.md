# CLAUDE.md

Guidance for AI agents working in this repository. Read [ARCHITECTURE.md](ARCHITECTURE.md) first.

## Layout

- `backend/` — .NET 10 solution `McpStore.sln`: `src/McpStore.Domain` (entities, rules, no deps) →
  `src/McpStore.Application` (services, DTOs, validators, registry/marketplace builders, abstractions) →
  `src/McpStore.Infrastructure` (EF Core, migrations, gateway, git marketplace) → `src/McpStore.Api`
  (controllers, auth, dev IdP, MCP endpoints). Tests in `backend/tests`.
- `frontend/` — Angular 21 SPA (standalone components, signals, Material + Tailwind, Jest, Playwright).

## Commands

```bash
cd backend && dotnet build            # warnings are errors (analyzers + code style)
cd backend && dotnet test             # Microsoft.Testing.Platform runner (see global.json)
cd backend && dotnet test --project tests/McpStore.Api.Tests
cd backend && dotnet run --project src/McpStore.Api      # http://127.0.0.1:5080
cd frontend && npm ci && npm start                       # http://127.0.0.1:4200
cd frontend && npm test && npm run build
cd frontend && npm run e2e                               # needs the API running
docker compose up --build
```

EF migrations (two providers, two migration sets):

```bash
cd backend && dotnet tool restore
dotnet ef migrations add <Name> -p src/McpStore.Infrastructure -s src/McpStore.Api -c SqliteStoreDbContext -o Persistence/Migrations/Sqlite
dotnet ef migrations add <Name> -p src/McpStore.Infrastructure -s src/McpStore.Api -c PostgresStoreDbContext -o Persistence/Migrations/Postgres
```

## Conventions

- Always use `127.0.0.1` (never `localhost`) and avoid ports 8000 / 5173 on this machine.
- REST JSON is **snake_case**; documents built as `JsonObject` (server.json, marketplace.json, MCP
  configs, registry v0) keep their spec casing (camelCase).
- Controllers stay thin; business rules live in Application services that throw application exceptions
  (`NotFoundException`, `ForbiddenException`, `ConflictException`, `ValidationException`, …) mapped to
  problem details by `AppExceptionHandler`. Validation failures are `422`.
- Entity ids are client-generated (`ValueGeneratedNever`); add new child rows explicitly (`db.X.Add`).
- Secrets (gateway env/headers) go through `ISecretProtector` (Data Protection); never log them.
- Use `[LoggerMessage]` source-generated logging; pass `CancellationToken` everywhere.
- Integration tests share one `StoreApiFactory` host (assembly fixture) and run in parallel across
  classes: use unique names for data you create.
- Frontend: standalone components, `inject()`, signals, `@if/@for` control flow, typed API services in
  `core/api`, no `any`.

## Guardrails

- The dev IdP (`Auth:Providers:Dev`) is for local work and tests only; production signs in through Entra /
  Duende / OIDC providers (`Auth:Providers:*`), never a store password.
- Marketplace output must stay remote-only: MCP plugins of `type: "http"`/`"sse"` and skill plugins; never
  emit `command`-based MCP servers.
- The gateway runs third-party packages: keep hosted stdio admin-only and keep the minimal environment policy.
  Owners/managers may proxy remote servers only; the proxy checks the caller can see the server.
- Visibility rules live in `CatalogAccess`: every new read path must filter with it; hidden entries are 404.
- MCP clients sign in through the store's OAuth server (`/oauth/*`, [docs/mcp-oauth.md](docs/mcp-oauth.md)): users
  always come from `Auth:Providers:*`; keep PKCE, single-use codes, refresh rotation, audience binding and the
  per-request grant check; tokens/codes stored hashed, provider refresh tokens encrypted.
- Connection secrets, user credentials and Azure DevOps tokens are write-only in the API and encrypted;
  `IAzureDevOpsClient` is faked in tests (`FakeAzureDevOps`), never call dev.azure.com from tests.
- Commit messages end with the `Co-Authored-By` trailer used in the history.
