# Authentication setup

MCP Store is provider-agnostic: the API validates OAuth 2.0 / OpenID Connect access tokens from **one
configured issuer**, and the Angular SPA signs in with **Authorization Code + PKCE** as a public client.
Switching provider is configuration only — no code change.

```
Browser ──PKCE──▶ Identity provider ──access token──▶ SPA ──Bearer──▶ API (/api, /mcp, /gateway)
MCP client ──(RFC 9728 discovery → OAuth)──▶ Identity provider        ──Bearer──▶ API
CLI / CI ──Personal access token (mcps_…)──────────────────────────────▶ API
```

## Settings (`Auth` section, env vars `Auth__*`)

| Setting | Default | Meaning |
| --- | --- | --- |
| `Auth:Mode` | `Dev` | `Dev` = embedded development issuer at `{Store:PublicUrl}/dev-idp`; `Oidc` = external provider |
| `Auth:Authority` | — | Issuer URL. Discovery is read from `{Authority}/.well-known/openid-configuration` |
| `Auth:MetadataAddress` | — | Optional explicit discovery document URL |
| `Auth:Audience` | — | Expected `aud` claim. Empty = audience not validated (only acceptable for providers that do not issue one) |
| `Auth:ClientId` | `mcp-store-web` | Public SPA client id (served to the SPA by `GET /api/auth/config`) |
| `Auth:Scopes` | `openid profile email` | Scopes requested by the SPA. Add the API scope (and `offline_access` for refresh tokens) |
| `Auth:RolesClaim` | `roles` | Claim carrying roles |
| `Auth:AdminRoles` | `admin`, `mcp-store-admin`, `MCPStore.Admin` | Role values granting the admin console / gateway configuration |
| `Auth:AcceptedIssuers` | — | Extra issuers to accept (e.g. Entra v1 `https://sts.windows.net/<tenant>/`) |
| `Auth:UserInfoFallback` | `true` | Accept opaque (reference) tokens by calling the provider's `userinfo` endpoint |
| `Auth:RequireHttpsMetadata` | `true` | Set `false` only for a local provider on plain HTTP |
| `Auth:NameClaim` / `EmailClaim` / `UsernameClaim` | `name` / `email` / `preferred_username` | Profile claims used to provision the store user |
| `Auth:ClockSkewSeconds` | `60` | Token lifetime tolerance |

Users are provisioned on first request, keyed by `(issuer, sub)`. Signing keys (JWKS) are discovered and
cached, and refreshed automatically on an unknown `kid`.

Redirect URIs to register for the SPA (replace the origin with your `Store:FrontendUrl`):

- `http://127.0.0.1:4200/auth/callback` (sign-in)
- `http://127.0.0.1:4200/` (post-logout)

Allowed CORS / web origins: `http://127.0.0.1:4200`.

The SPA renews sessions with **refresh tokens** (requested when the scopes include `offline_access`);
without `offline_access` users sign in again when the access token expires.

## Development identity provider (`Auth:Mode=Dev`)

The API embeds a tiny OIDC issuer for local work and tests: discovery, JWKS, authorize (login form),
token (PKCE, refresh), userinfo, end-session and **dynamic client registration** (RFC 7591), so MCP
clients such as VS Code and Claude Code can sign in to `/mcp` and `/gateway/<slug>/mcp` out of the box.

| User | Password | Roles |
| --- | --- | --- |
| `admin` | `admin` | `admin` |
| `alice` | `alice` | `publisher` |
| `bob` | `bob` | — |

Override with `DevIdp:Users`. The signing key is generated under `Store:DataDirectory` unless
`DevIdp:SigningKeyPem` is set. **Never run `Dev` mode in production**; the API logs a warning at start-up
and hides `/dev-idp` in `Oidc` mode.

## Microsoft Entra ID

1. **App registration "MCP Store API"** → *Expose an API*: Application ID URI `api://mcp-store`, add scope
   `access_as_user`. *Manifest*: set `"requestedAccessTokenVersion": 2`. *App roles*: add `MCPStore.Admin`
   (allowed member types: Users/Groups) and assign it to administrators in *Enterprise applications*.
2. **App registration "MCP Store Web"** → *Authentication* → add platform **Single-page application** with
   the redirect URIs above. *API permissions*: add `MCP Store API / access_as_user`, grant consent.
3. Configure the API:

```bash
Auth__Mode=Oidc
Auth__Authority=https://login.microsoftonline.com/<tenant-id>/v2.0
Auth__Audience=api://mcp-store          # or the API's client id (GUID) if you kept the default URI
Auth__ClientId=<web-app-client-id>
Auth__Scopes="openid profile email offline_access api://mcp-store/access_as_user"
Auth__RolesClaim=roles
Auth__AcceptedIssuers__0=https://sts.windows.net/<tenant-id>/   # only if some tokens are still v1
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
    RedirectUris = { "http://127.0.0.1:4200/auth/callback" },
    PostLogoutRedirectUris = { "http://127.0.0.1:4200/" },
    AllowedCorsOrigins = { "http://127.0.0.1:4200" },
    AllowedScopes = { "openid", "profile", "email", "mcp-store" },
},
```

```bash
Auth__Mode=Oidc
Auth__Authority=https://localhost:5001          # your IdentityServer issuer
Auth__Audience=mcp-store
Auth__ClientId=mcp-store-web
Auth__Scopes="openid profile email offline_access mcp-store"
Auth__RolesClaim=role
Auth__RequireHttpsMetadata=false                # only for a local plain-HTTP instance
```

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
Auth__Mode=Oidc
Auth__Authority=http://127.0.0.1:8080/realms/mcp
Auth__Audience=mcp-store-web
Auth__ClientId=mcp-store-web
Auth__Scopes="openid profile email offline_access mcp-store"
Auth__RolesClaim=roles
Auth__RequireHttpsMetadata=false                # local only
```

Keycloak supports anonymous dynamic client registration (enable it under *Clients → Client registration*)
for MCP clients.

## Other providers (Auth0, Okta, Google, …)

Any OIDC provider issuing JWT access tokens works with `Authority` + `Audience` + `ClientId` + `Scopes`.
Providers issuing opaque access tokens (e.g. Google) work through `UserInfoFallback`.

## MCP clients and personal access tokens

`/mcp` and `/gateway/<slug>/mcp` answer `401` with
`WWW-Authenticate: Bearer resource_metadata="{PublicUrl}/.well-known/oauth-protected-resource/<path>"`
(RFC 9728); the metadata points at the configured issuer, so MCP clients run the standard OAuth flow.

For scripts and clients without OAuth support, create a **personal access token** in the UI
(*Dashboard → Access tokens*) or with `POST /api/auth/tokens`, and send it as
`Authorization: Bearer mcps_…`. Tokens are stored hashed, can expire and can be revoked.

## Troubleshooting

- `GET /api/health` shows the auth mode and the effective issuer; `GET /api/auth/config` shows what the
  SPA uses.
- `401` with `Token audience is not accepted` → align `Auth:Audience` with the token's `aud`.
- Issuer mismatch with Entra → use the v2.0 authority and `requestedAccessTokenVersion: 2`, or add the v1
  issuer to `Auth:AcceptedIssuers`.
- Not an admin → check the role claim name (`Auth:RolesClaim`) and value (`Auth:AdminRoles`) in the token.
