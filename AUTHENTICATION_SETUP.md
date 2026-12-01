# Authentication setup

MCP Store signs users in **through their identity provider**, exactly like Agentic: the whole SPA sits behind a
full-screen login page with one button per enabled provider — Microsoft Entra ID (Azure AD), Duende
IdentityServer, Keycloak or any OpenID Connect provider. The store never sees a password.

1. The SPA runs **Authorization Code + PKCE** (public client) at the chosen provider, which redirects back to
   `/auth/callback/<provider>`.
2. The SPA posts the provider's **ID token** to `POST /api/auth/<provider>/token`. The API validates it
   (signature from the provider's JWKS, issuer, audience = the SPA `ClientId`, lifetime), provisions the user
   and returns a **store session token** (signed by the store, `Auth:SessionLifetimeMinutes`, default 8 h).
3. Every API call uses the session token. When it expires the user is sent back to the login page
   ("Your session has expired"). Sign-out ends the store session only (the provider session is kept).

Because only the ID token is exchanged, the SPA needs nothing but `openid profile email` — an existing app
registration (for example Agentic's) works as is once the store's redirect URI is added. MCP clients and
scripts can still call the API directly with provider access tokens or personal access tokens.

```
Browser ─"Microsoft"─PKCE─▶ Entra ID ─ID token─▶ SPA ─POST /api/auth/AzureAd/token─▶ API ─session token─▶ SPA
        ─"Duende"────PKCE─▶ Duende   ─ID token─▶ SPA ─POST /api/auth/Duende/token──▶ API      (Bearer on /api)
MCP client ──(RFC 9728 → store /oauth)──▶ provider sign-in ──▶ store access token ──▶ API (/mcp, /gateway)
CLI / CI ──Personal access token (mcps_…)──────────────────────────────▶ API
```

## Providers (`AuthProviders:<name>`, env vars `AuthProviders__<name>__*`)

The schema is Agentic's. Each provider uses **two app registrations**:

- **`SpaClientId`** is the SPA's public app. It has no secret and redirects to `/auth/callback/<name>`.
- **`ClientId` + `ClientSecret`** is the backend's app. It is a confidential client whose redirect is the store's
  `OAuthServer:CallbackUrl`, used when MCP clients sign in.

One registration can still serve both sides: if only `ClientId` is set, the SPA uses it too.

```jsonc
"AuthProviders": {
  "AzureAd": {
    "Type": "FrontendOidc",          // kind inferred from the name/authority (AzureAd, Duende, Keycloak, Oidc)
    "TenantId": "<tenant-id>",       // Entra: Authority defaults to https://login.microsoftonline.com/{TenantId}/v2.0
    "SpaClientId": "<spa-app-id>",   // the SPA signs in with this public app
    "ClientId": "<backend-app-id>",  // the backend's app (MCP OAuth callback)
    "ClientSecret": "<secret>",      // secret of the backend app, never in git
    "Scopes": "openid profile email offline_access"
  }
}
```

The SPA reads its providers from `GET /api/auth/config`, in the same shape (public values only):
`{ "providers": [{ "name", "type": "FrontendOidc", "authority", "clientId", "scopes", "tenantId" }] }`. The `clientId`
there is the `SpaClientId`. The store adds three extras: `displayName`, `kind` (button icon) and `redirectUri`.

The SPA's own `assets/config.json` is `{ "production": false, "apiUrl": "http://127.0.0.1:5080/api" }`. In Docker,
the `API_URL` and `PRODUCTION` variables set it. The older `Auth:Providers:<name>` section is still read, but
`AuthProviders` wins when both define the same provider.

`appsettings.json` ships three entries, all disabled: `AzureAd` and `Duende` (pre-filled) and `Dev` (the built-in
development issuer). The login page shows exactly the providers you enable; buttons are sorted by `Order`, and the
first enabled provider is also the one advertised first to MCP clients. With no provider enabled at all, the API
falls back to the dev issuer so a fresh clone still starts. Enable `Dev` explicitly (the example
`appsettings.Development.json` does) to keep it next to a real provider; removing `Dev` from your settings, or
setting `"Enabled": false`, hides the *local only* button. Settings are read at start-up: restart the API after a change.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Enabled` | `false` | Show the button and accept this provider's tokens |
| `Type` | `FrontendOidc` | `FrontendOidc` (kind inferred from the name and authority), or explicitly `AzureAd`, `Duende`, `Keycloak`, `Oidc` or `Dev`. Drives defaults and the button icon |
| `DisplayName` | per type | Button label: "Continue with *Microsoft*" |
| `Order` | `100` | Button order / primary provider |
| `Authority` | — | Issuer URL. For `AzureAd` defaults to `https://login.microsoftonline.com/{TenantId}/v2.0` |
| `TenantId` | — | Entra tenant (also accepts the v1 issuer `https://sts.windows.net/{TenantId}/`) |
| `MetadataAddress` | — | Explicit discovery document URL |
| `SpaClientId` | `ClientId` | **The SPA's public app** (no secret). The SPA signs in with it, and its ID tokens are accepted |
| `ClientId` | `SpaClientId` | **The backend's app**: the store's client when MCP clients sign in (`/oauth/callback`). Its tokens are accepted too |
| `ClientSecret` | — | Secret of the `ClientId` app. Only the store's MCP authorization server uses it. Never in git |
| `Audience` | — | Expected `aud`. Empty = not validated (only for providers that issue none) |
| `Scopes` | `openid profile email` | Scopes requested by the SPA. Include the API scope, and `offline_access` for refresh tokens |
| `RolesClaim` | `roles` (`role` for Duende) | Claim carrying roles. Keycloak `realm_access.roles` is auto-detected |
| `AcceptedIssuers` | — | Extra issuers to accept |
| `UserInfoFallback` | `true` | Accept opaque (reference) tokens through the provider's `userinfo` endpoint |
| `RequireHttpsMetadata` | `true` | `false` only for a local provider on plain HTTP |

Shared settings: `Auth:AdminRoles` (`admin`, `mcp-store-admin`, `MCPStore.Admin`) grant the admin console and
gateway configuration whichever provider issued the token; `Auth:AdminUsers` (emails or usernames) are admins
regardless of roles — use it to bootstrap the first administrator; `Auth:SessionLifetimeMinutes` (`480`) and
`Auth:SessionSigningKeyPem` (generated under `Store:DataDirectory` when empty — set it when several API instances
share sessions); `Auth:NameClaim` / `EmailClaim` / `UsernameClaim`
(`name` / `email` / `preferred_username`) and `Auth:ClockSkewSeconds` (`60`).

The API refuses to start when an enabled provider lacks its `Authority`/`TenantId`, or has neither `ClientId` nor `SpaClientId`.

Users are provisioned on first request, keyed by `(issuer, sub)` — the same person signing in through two
providers gets two store accounts. Signing keys (JWKS) are discovered and cached per provider, and refreshed
automatically on an unknown `kid`.

Register at **every** provider (replace the origin with your `Store:FrontendUrl`):

- redirect URI `http://127.0.0.1:4200/auth/callback/<provider>` — `/auth/callback/AzureAd`, `/auth/callback/Duende`, … (one per provider, like Agentic)
  — or set `AuthProviders:<name>:RedirectUri` to the exact URI already registered there. Entra compares it
  **case-sensitively** and per host (`localhost` ≠ `127.0.0.1`). An absolute URI on another origin makes the login
  page restart on that origin first, so the PKCE state and the store session live where the callback lands.
- post-logout redirect URI `http://127.0.0.1:4200/`
- allowed CORS / web origin `http://127.0.0.1:4200`

The SPA renews sessions with **refresh tokens** when the scopes include `offline_access`; otherwise users sign
in again when the access token expires.

**Reusing Agentic's Entra app registration locally** (keeps the IDs out of git): copy the template and fill it in.

```bash
cd backend/src/McpStore.Api
cp appsettings.Development.example.json appsettings.Development.json
```

`appsettings.Development.json` is git-ignored and holds every local secret: `AuthProviders:AzureAd`
(`TenantId`, `SpaClientId`, `ClientId`, `ClientSecret`, `Scopes`, `RedirectUri`, copied from Agentic's config), `Auth:AdminUsers` and the
`AzureDevOps` section. It is only read when `ASPNETCORE_ENVIRONMENT=Development` (the default of `dotnet run`).
`dotnet user-secrets` still works and overrides it if you prefer.

`http://localhost:4200/auth/callback/AzureAd` is the *Single-page application* redirect URI Agentic's registration
already has (exact case). Clicking **Microsoft** on `http://127.0.0.1:4200` moves to `http://localhost:4200`
before redirecting; stay on `localhost:4200` afterwards (the session is stored per origin).

**Production:** enable your provider(s) and leave `Dev` disabled (the default). The legacy
single-provider settings (`Auth:Mode=Oidc` + top-level `Auth:Authority`, `Auth:ClientId`, …) still work: they
add a provider named `oidc` and disable the dev issuer.

## Development identity provider (`AuthProviders:Dev`)

The **"Continue with Development account"** button (marked *local only*) uses a tiny OIDC issuer embedded in
the API, for local work and tests: discovery, JWKS, authorize (login form), token (PKCE, refresh), userinfo,
end-session and dynamic client registration. It is also a provider choice on the store's MCP consent page, so
MCP clients such as VS Code and Claude Code can sign in to `/mcp` and `/gateway/<slug>/mcp` out of the box.

| User | Password | Roles |
| --- | --- | --- |
| `admin` | `admin` | `admin` |
| `alice` | `alice` | `publisher` |
| `bob` | `bob` | — |

Override with `DevIdp:Users`. The signing key is generated under `Store:DataDirectory` unless
`DevIdp:SigningKeyPem` is set. **Never enable it in production**: the API logs a warning at start-up while it
is enabled and answers `404` on `/dev-idp` when it is not.

## Microsoft Entra ID

1. **App registration "MCP Store API"** → *Expose an API*: Application ID URI `api://mcp-store`, add scope
   `access_as_user`. *Manifest*: set `"requestedAccessTokenVersion": 2`. *App roles*: add `MCPStore.Admin`
   (allowed member types: Users/Groups) and assign it to administrators in *Enterprise applications*.
2. **App registration "MCP Store Web"** → *Authentication* → add platform **Single-page application** with
   the redirect URIs above. *API permissions*: add `MCP Store API / access_as_user`, grant consent.
3. MCP clients: on the same registration add a **Web** platform with the redirect URI
   `{Store:PublicUrl}/oauth/callback` (or `OAuthServer:CallbackUrl`, e.g. `https://127.0.0.1:5443/oauth/callback`)
   and create a client secret (*Certificates & secrets*) for `ClientSecret`. See
   [docs/mcp-oauth.md](docs/mcp-oauth.md).
4. Enable the provider:

```bash
AuthProviders__AzureAd__Enabled=true
AuthProviders__AzureAd__TenantId=<tenant-id>
AuthProviders__AzureAd__ClientId=<web-app-client-id>
AuthProviders__AzureAd__Audience=api://mcp-store   # or the API's client id (GUID) if you kept the default URI
# Scopes default to "openid profile email offline_access api://mcp-store/access_as_user", RolesClaim to "roles".
```

Or in `appsettings.Production.json`:

```json
"AuthProviders": {
  "AzureAd": { "Enabled": true, "TenantId": "<tenant-id>", "SpaClientId": "<spa-app-client-id>", "ClientId": "<backend-app-client-id>" }
}
```

Entra supports neither dynamic client registration nor MCP resource indicators: that is why MCP clients register
with the store, which signs users in to Entra with its own registration.

## Duende IdentityServer

Add an API scope / resource and a public PKCE client:

```csharp
new ApiScope("mcp-store", "MCP Store API"),
new ApiResource("mcp-store") { Scopes = { "mcp-store" }, UserClaims = { "role", "name", "email" } },

new Client
{
    ClientId = "mcp-store-web",
    RequireClientSecret = false,
    AllowedGrantTypes = GrantTypes.Code,
    RequirePkce = true,
    AllowOfflineAccess = true,
    RedirectUris = { "http://127.0.0.1:4200/auth/callback/Duende" },
    PostLogoutRedirectUris = { "http://127.0.0.1:4200/" },
    AllowedCorsOrigins = { "http://127.0.0.1:4200" },
    AllowedScopes = { "openid", "profile", "email", "mcp-store" },
},
```

```bash
AuthProviders__Duende__Enabled=true
AuthProviders__Duende__Authority=https://identity.example.com   # exactly the issuer IdentityServer emits
AuthProviders__Duende__ClientId=mcp-store-web
AuthProviders__Duende__Audience=mcp-store
AuthProviders__Duende__Scopes="openid profile email offline_access mcp-store"
# RolesClaim defaults to "role" for Duende.
```

**Reusing Agentic's local TheIdServer** (`https://127.0.0.1:5001`, public client `spa`, API scope
`theidservertokenapi`): the pre-filled `Duende` entry already matches, so only enable it —

```bash
AuthProviders__Duende__Enabled=true
```

— and add `http://127.0.0.1:4200/auth/callback/Duende` to the `spa` client's redirect URIs,
`http://127.0.0.1:4200/` to its post-logout URIs and `http://127.0.0.1:4200` to its allowed CORS origins. The
issuer must stay exactly as TheIdServer emits it (`https://127.0.0.1:5001`), and its development certificate
must be trusted by the machine running the API.

If the client uses reference tokens (`AccessTokenType = Reference`), keep `Auth:UserInfoFallback=true`.
For MCP clients, add one confidential client with redirect URI `{Store:PublicUrl}/oauth/callback` and set
`AuthProviders__Duende__ClientSecret` (see [docs/mcp-oauth.md](docs/mcp-oauth.md)); no DCR package is needed.

## Keycloak

1. Realm `mcp`, client **`mcp-store-web`**: *Client authentication* off, *Standard flow* on, PKCE method
   `S256` (Advanced), valid redirect URIs and web origins as above.
2. Audience: *Client scopes* → create `mcp-store` → *Mappers* → *Audience* mapper with included client
   audience `mcp-store-web` (or a dedicated bearer-only client `mcp-store`), add the scope to the client.
3. Roles: create realm role `mcp-store-admin`; add a *User Realm Role* mapper with claim name `roles`
   (multivalued, in access token) to the `mcp-store` scope.

```bash
AuthProviders__Keycloak__Enabled=true
AuthProviders__Keycloak__Type=Keycloak
AuthProviders__Keycloak__Authority=http://127.0.0.1:8080/realms/mcp
AuthProviders__Keycloak__ClientId=mcp-store-web
AuthProviders__Keycloak__Audience=mcp-store-web
AuthProviders__Keycloak__Scopes="openid profile email offline_access mcp-store"
AuthProviders__Keycloak__RequireHttpsMetadata=false   # local only
```

For MCP clients, turn *Client authentication* on, add the redirect URI `{Store:PublicUrl}/oauth/callback` and set
`ClientSecret` (see [docs/mcp-oauth.md](docs/mcp-oauth.md)).

## Other providers (Auth0, Okta, Google, …)

Add an entry with `Type=Oidc` (any name, e.g. `AuthProviders:Okta`) and `Authority` + `ClientId` +
`Audience` + `Scopes`.
Providers issuing opaque access tokens (e.g. Google) work through `UserInfoFallback`.

## MCP clients and personal access tokens

`/mcp` and `/gateway/<slug>/mcp` answer `401` with
`WWW-Authenticate: Bearer resource_metadata="{PublicUrl}/.well-known/oauth-protected-resource/<path>"`
(RFC 9728); the metadata lists the store itself in `authorization_servers`. MCP clients register with the
store (`/oauth/register` or a client metadata document URL), the user picks a provider on the store's consent
page, and the client receives a store access token bound to that endpoint. The flow, settings, client approval
and security model are described in [docs/mcp-oauth.md](docs/mcp-oauth.md). `OAuthServer:Enabled=false`
restores the old behaviour (the providers listed directly).

For scripts and clients without OAuth support, create a **personal access token** in the UI
(*Dashboard → Access tokens*) or with `POST /api/auth/tokens`, and send it as
`Authorization: Bearer mcps_…`. Tokens are stored hashed, can expire and can be revoked.

## Azure DevOps (skill import)

The *Connect with Microsoft* button for Azure DevOps reuses the AzureAd provider's app registration unless
`AzureDevOps:ClientId` / `TenantId` are set. On that app:

1. *Certificates & secrets* → new client secret → `AzureDevOps:ClientSecret` in
   `backend/src/McpStore.Api/appsettings.Development.json`. Without a secret users connect with a PAT instead.
2. *Authentication* → **Web** platform → redirect URI `{Store:PublicUrl}/api/devops/oauth/callback`
   (e.g. `http://localhost:5080/api/devops/oauth/callback`; set `AzureDevOps:RedirectUri` to the exact value,
   it is case sensitive). The SPA redirect URIs of the sign-in cannot be used: the code is redeemed by the API.
3. *API permissions* → Azure DevOps → delegated `user_impersonation` (admin consent if your tenant requires it).

The store requests `499b84ac-1321-427f-aa17-267ca6975798/user_impersonation offline_access`, keeps the tokens
encrypted and refreshes them for background synchronisation.

## Troubleshooting

- `GET /api/health` lists the enabled providers and the primary issuer; `GET /api/auth/config` shows exactly
  what the SPA uses.
- "Could not reach <provider>" on the sign-in page → the SPA could not load the provider's discovery
  document: wrong `Authority`, provider down, untrusted certificate or missing CORS origin.
- `401` with `Token audience is not accepted` → align the provider's `Audience` with the token's `aud`.
- `401` with `Token issuer is not trusted` → the token's `iss` matches no enabled provider: fix `Authority`,
  or add the alias to `AcceptedIssuers` (Entra v1 tokens are accepted automatically when `TenantId` is set).
- MCP client sign-in errors (AADSTS9010010, AADSTS50011, pending application) → see the troubleshooting
  section of [docs/mcp-oauth.md](docs/mcp-oauth.md).
- Not an admin → check the role claim (`RolesClaim`) and its values (`Auth:AdminRoles`) in the token.
