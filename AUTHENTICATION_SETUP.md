# Authentication setup

MCP Store signs users in **through their identity provider**, like Agentic: the sign-in page shows one
**"Continue with …"** button per enabled provider — Microsoft Entra ID (Azure AD), Duende IdentityServer,
Keycloak or any OpenID Connect provider. The Angular SPA runs **Authorization Code + PKCE** as a public client
against the chosen provider, and the API validates that provider's access tokens. The store never sees a
password; administrator access comes from the roles the provider puts in the token.

```
Browser ──"Continue with Microsoft"──PKCE──▶ Entra ID ─┐
        ──"Continue with Duende"─────PKCE──▶ Duende ───┼─access token──▶ SPA ──Bearer──▶ API (/api, /mcp, /gateway)
MCP client ──(RFC 9728 discovery → OAuth)──▶ provider ──┘                         (scheme picked by the token's iss)
CLI / CI ──Personal access token (mcps_…)─────────────────────────────────────────▶ API
```

## Providers (`Auth:Providers:<name>`, env vars `Auth__Providers__<name>__*`)

`appsettings.json` ships three entries: `AzureAd` and `Duende` (disabled, pre-filled) and `Dev` (enabled, local
only). Enable any combination; buttons are sorted by `Order`, and the first enabled provider is also the one
advertised first to MCP clients.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Enabled` | `false` | Show the button and accept this provider's tokens |
| `Type` | `Oidc` | `AzureAd`, `Duende`, `Keycloak`, `Oidc` or `Dev`; drives defaults and the button icon |
| `DisplayName` | per type | Button label: "Continue with *Microsoft*" |
| `Order` | `100` | Button order / primary provider |
| `Authority` | — | Issuer URL. For `AzureAd` defaults to `https://login.microsoftonline.com/{TenantId}/v2.0` |
| `TenantId` | — | Entra tenant (also accepts the v1 issuer `https://sts.windows.net/{TenantId}/`) |
| `MetadataAddress` | — | Explicit discovery document URL |
| `ClientId` | — | **Public SPA client** (no secret) |
| `Audience` | — | Expected `aud`. Empty = not validated (only for providers that issue none) |
| `Scopes` | `openid profile email` | Scopes requested by the SPA. Include the API scope, and `offline_access` for refresh tokens |
| `RolesClaim` | `roles` (`role` for Duende) | Claim carrying roles. Keycloak `realm_access.roles` is auto-detected |
| `AcceptedIssuers` | — | Extra issuers to accept |
| `UserInfoFallback` | `true` | Accept opaque (reference) tokens through the provider's `userinfo` endpoint |
| `RequireHttpsMetadata` | `true` | `false` only for a local provider on plain HTTP |

Shared settings: `Auth:AdminRoles` (`admin`, `mcp-store-admin`, `MCPStore.Admin`) grant the admin console and
gateway configuration whichever provider issued the token; `Auth:NameClaim` / `EmailClaim` / `UsernameClaim`
(`name` / `email` / `preferred_username`) and `Auth:ClockSkewSeconds` (`60`).

The API refuses to start when an enabled provider lacks its `Authority`/`TenantId` or `ClientId`.

Users are provisioned on first request, keyed by `(issuer, sub)` — the same person signing in through two
providers gets two store accounts. Signing keys (JWKS) are discovered and cached per provider, and refreshed
automatically on an unknown `kid`.

Register at **every** provider (replace the origin with your `Store:FrontendUrl`):

- redirect URI `http://127.0.0.1:4200/auth/callback/<provider>` — `/auth/callback/azuread`, `/auth/callback/duende`, … (one per provider, like Agentic)
- post-logout redirect URI `http://127.0.0.1:4200/`
- allowed CORS / web origin `http://127.0.0.1:4200`

The SPA renews sessions with **refresh tokens** when the scopes include `offline_access`; otherwise users sign
in again when the access token expires.

**Production:** enable your provider(s) and set `Auth__Providers__Dev__Enabled=false`. The legacy
single-provider settings (`Auth:Mode=Oidc` + top-level `Auth:Authority`, `Auth:ClientId`, …) still work: they
add a provider named `oidc` and disable the dev issuer.

## Development identity provider (`Auth:Providers:Dev`)

The **"Continue with Development account"** button (marked *local only*) uses a tiny OIDC issuer embedded in
the API, for local work and tests. It embeds a tiny OIDC issuer for local work and tests: discovery, JWKS, authorize (login form),
token (PKCE, refresh), userinfo, end-session and **dynamic client registration** (RFC 7591), so MCP
clients such as VS Code and Claude Code can sign in to `/mcp` and `/gateway/<slug>/mcp` out of the box.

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
3. Enable the provider:

```bash
Auth__Providers__AzureAd__Enabled=true
Auth__Providers__AzureAd__TenantId=<tenant-id>
Auth__Providers__AzureAd__ClientId=<web-app-client-id>
Auth__Providers__AzureAd__Audience=api://mcp-store   # or the API's client id (GUID) if you kept the default URI
# Scopes default to "openid profile email offline_access api://mcp-store/access_as_user", RolesClaim to "roles".
```

Or in `appsettings.Production.json`:

```json
"Auth": {
  "Providers": {
    "AzureAd": { "Enabled": true, "TenantId": "<tenant-id>", "ClientId": "<web-app-client-id>" },
    "Dev": { "Enabled": false }
  }
}
```

Entra does not support dynamic client registration: MCP clients need a pre-registered public client
(another SPA/native registration) or a personal access token.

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
    RedirectUris = { "http://127.0.0.1:4200/auth/callback/duende" },
    PostLogoutRedirectUris = { "http://127.0.0.1:4200/" },
    AllowedCorsOrigins = { "http://127.0.0.1:4200" },
    AllowedScopes = { "openid", "profile", "email", "mcp-store" },
},
```

```bash
Auth__Providers__Duende__Enabled=true
Auth__Providers__Duende__Authority=https://identity.example.com   # exactly the issuer IdentityServer emits
Auth__Providers__Duende__ClientId=mcp-store-web
Auth__Providers__Duende__Audience=mcp-store
Auth__Providers__Duende__Scopes="openid profile email offline_access mcp-store"
# RolesClaim defaults to "role" for Duende.
```

**Reusing Agentic's local TheIdServer** (`https://localhost:5001`, public client `spa`, API scope
`theidservertokenapi`): the pre-filled `Duende` entry already matches, so only enable it —

```bash
Auth__Providers__Duende__Enabled=true
```

— and add `http://127.0.0.1:4200/auth/callback/duende` to the `spa` client's redirect URIs,
`http://127.0.0.1:4200/` to its post-logout URIs and `http://127.0.0.1:4200` to its allowed CORS origins. The
issuer must stay exactly as TheIdServer emits it (`https://localhost:5001`), and its development certificate
must be trusted by the machine running the API.

If the client uses reference tokens (`AccessTokenType = Reference`), keep `Auth:UserInfoFallback=true`.
Duende supports dynamic client registration through its DCR package if MCP clients should self-register.

## Keycloak

1. Realm `mcp`, client **`mcp-store-web`**: *Client authentication* off, *Standard flow* on, PKCE method
   `S256` (Advanced), valid redirect URIs and web origins as above.
2. Audience: *Client scopes* → create `mcp-store` → *Mappers* → *Audience* mapper with included client
   audience `mcp-store-web` (or a dedicated bearer-only client `mcp-store`), add the scope to the client.
3. Roles: create realm role `mcp-store-admin`; add a *User Realm Role* mapper with claim name `roles`
   (multivalued, in access token) to the `mcp-store` scope.

```bash
Auth__Providers__Keycloak__Enabled=true
Auth__Providers__Keycloak__Type=Keycloak
Auth__Providers__Keycloak__Authority=http://127.0.0.1:8080/realms/mcp
Auth__Providers__Keycloak__ClientId=mcp-store-web
Auth__Providers__Keycloak__Audience=mcp-store-web
Auth__Providers__Keycloak__Scopes="openid profile email offline_access mcp-store"
Auth__Providers__Keycloak__RequireHttpsMetadata=false   # local only
```

Keycloak supports anonymous dynamic client registration (enable it under *Clients → Client registration*)
for MCP clients.

## Other providers (Auth0, Okta, Google, …)

Add an entry with `Type=Oidc` (any name, e.g. `Auth:Providers:Okta`) and `Authority` + `ClientId` +
`Audience` + `Scopes`.
Providers issuing opaque access tokens (e.g. Google) work through `UserInfoFallback`.

## MCP clients and personal access tokens

`/mcp` and `/gateway/<slug>/mcp` answer `401` with
`WWW-Authenticate: Bearer resource_metadata="{PublicUrl}/.well-known/oauth-protected-resource/<path>"`
(RFC 9728); the metadata lists every enabled issuer in `authorization_servers` (primary first), so MCP clients
run the standard OAuth flow against it.

For scripts and clients without OAuth support, create a **personal access token** in the UI
(*Dashboard → Access tokens*) or with `POST /api/auth/tokens`, and send it as
`Authorization: Bearer mcps_…`. Tokens are stored hashed, can expire and can be revoked.

## Troubleshooting

- `GET /api/health` lists the enabled providers and the primary issuer; `GET /api/auth/config` shows exactly
  what the SPA uses.
- "Could not reach <provider>" on the sign-in page → the SPA could not load the provider's discovery
  document: wrong `Authority`, provider down, untrusted certificate or missing CORS origin.
- `401` with `Token audience is not accepted` → align the provider's `Audience` with the token's `aud`.
- `401` with `Token issuer is not trusted` → the token's `iss` matches no enabled provider: fix `Authority`,
  or add the alias to `AcceptedIssuers` (Entra v1 tokens are accepted automatically when `TenantId` is set).
- Not an admin → check the role claim (`RolesClaim`) and its values (`Auth:AdminRoles`) in the token.
