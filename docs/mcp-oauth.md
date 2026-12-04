# MCP client sign-in: the store as OAuth authorization server

MCP clients (VS Code, Claude Code, Cursor, any third-party agent) sign in to `/mcp` (or `/mcp/saved`) and `/gateway/<slug>/mcp`
through the store's own **OAuth 2.1 authorization server**. The store does not replace your identity provider:

- **Users** live in Microsoft Entra ID, Duende IdentityServer, Keycloak or another OIDC provider
  (`AuthProviders:*`). They sign in there, with that provider's MFA and conditional access, and their
  roles come from there.
- **Client applications** live in the store. They register themselves (dynamic registration or metadata
  documents) or an administrator creates them. Administrators approve, block and sign them out in
  *Admin → Applications*.
- **Only one app registration** is needed at each provider: the store's own. No registration per MCP client, and
  no need for the provider to support dynamic client registration or resource indicators (Entra supports
  neither).

This is the "authorization server in front of the IdP" pattern that GitHub, Atlassian and Cloudflare use for
their remote MCP servers.

## Flow

```
MCP client                         MCP Store (/oauth)                          Entra ID / Duende
    │ POST /mcp ──────────────────────▶ 401 WWW-Authenticate: resource_metadata=…
    │ GET /.well-known/oauth-protected-resource/mcp  → authorization_servers: [store]
    │ GET /.well-known/oauth-authorization-server     → endpoints, S256, DCR, CIMD
    │ POST /oauth/register (or a CIMD URL as client_id)
    │ browser: GET /oauth/authorize?…&code_challenge&resource
    │                                  consent page "Continue with Microsoft"
    │                                  POST /oauth/authorize ─────────────────▶ /authorize (store's app,
    │                                                                            PKCE, nonce, no resource)
    │                                                                 user signs in (MFA, CA policies)
    │                                  GET /oauth/callback ◀───────── code
    │                                  code → ID token + refresh token (confidential client)
    │                                  user provisioned, roles read from the ID token
    │ ◀── redirect_uri?code&state&iss
    │ POST /oauth/token (code + verifier) → at+jwt (aud = resource) + rotating refresh token
    │ POST /mcp  Authorization: Bearer …  ✔
    │ POST /oauth/token (refresh) ───── store redeems the provider refresh token ─▶ still enabled? new roles
```

Endpoints (all under `{Store:PublicUrl}`):

| Endpoint | Standard | Notes |
| --- | --- | --- |
| `/.well-known/oauth-protected-resource[/<path>]` | RFC 9728 | `authorization_servers = [{PublicUrl}]`, scopes `mcp offline_access` |
| `/.well-known/oauth-authorization-server`, `/.well-known/openid-configuration` | RFC 8414 | the store's metadata |
| `POST /oauth/register` | RFC 7591 | public clients only (`token_endpoint_auth_method: none`) |
| `GET /oauth/authorize` | OAuth 2.1 | consent page; `response_type=code`, PKCE S256 required, `resource` (RFC 8707) |
| `POST /oauth/authorize` | — | consent form (antiforgery), redirects to the chosen provider |
| `GET /oauth/callback` | — | provider redirect URI (`OAuthServer:CallbackUrl`) |
| `GET /oauth/upstream/callback` | — | redirect URI of the store at the authorization servers of gateway servers whose users authorize once (see below) |
| `POST /oauth/token` | OAuth 2.1 | `authorization_code` and `refresh_token` grants |
| `POST /oauth/revoke` | RFC 7009 | refresh tokens (revokes the grant) |
| `GET /oauth/jwks` | RFC 7517 | the store signing key |

Authorization responses carry `iss` (RFC 9207). Access tokens are RFC 9068 JWTs (`typ: at+jwt`) bound to one
resource: `{PublicUrl}/mcp`, `{PublicUrl}/mcp/saved` or `{PublicUrl}/gateway/<slug>/mcp`. When the client sends no `resource`, it is
`{PublicUrl}/mcp`.

### Chained authorization of a gateway server

When the `resource` is a gateway server that acts as each user with the *authorization* method, and the user who just
signed in has no usable token for it, `/oauth/callback` does not go back to the client yet. It sends the browser to
that server's own authorization server (the store is its client: PKCE, `resource`, redirect URI
`{PublicUrl}/oauth/upstream/callback`). The store code for the MCP client is created at once but stays unknown until
the user is back; it lives 10 minutes more. `/oauth/upstream/callback` checks the same browser binding cookie, stores
the user's tokens encrypted (`ServerCredentialEntity`) and finally redirects to the client. If the user refuses
there, the store sign-in still completes. Until the user is connected, the gateway answers store OAuth tokens with a
`401` (`error="invalid_token"`, `resource_metadata` of the gateway server) and `/oauth/token` refuses to refresh that
gateway resource (`invalid_grant`, the grant is revoked), so the client signs in again and the authorization is
chained; personal access tokens get a `409` with a link to the server page, where **Connect my account** runs the
same authorization. That path relays the code to the web app (`/connections/callback`),
which completes it with the signed-in user's token, so no one can attach their account to someone else's.

```
browser   /oauth/callback ── user signed in, store code issued (kept) ─▶ server AS /authorize (store's client, PKCE)
          /oauth/upstream/callback ◀── code ── tokens stored for the user ─▶ client redirect_uri?code&state&iss
```

## Configuration

### `OAuthServer` section

| Setting | Default | Meaning |
| --- | --- | --- |
| `Enabled` | `true` | The store is the authorization server. `false` advertises the providers directly (legacy; needs providers with DCR) |
| `CallbackUrl` | `{PublicUrl}/oauth/callback` | Redirect URI registered at the providers. Same **host** as `Store:PublicUrl` (the scheme and port may differ) |
| `AccessTokenLifetimeMinutes` | `60` | Access token lifetime |
| `RefreshTokenLifetimeDays` | `30` | Lifetime of each refresh token (rotated on every use) |
| `GrantLifetimeDays` | `90` | Absolute grant lifetime: the user signs in again after it |
| `GrantLifetimeWithoutUpstreamRefreshHours` | `8` | Grant lifetime when the provider returned no refresh token |
| `AuthorizationCodeLifetimeSeconds` | `120` | Authorization code lifetime |
| `DynamicClientRegistration` | `true` | Accept `POST /oauth/register` |
| `ClientIdMetadataDocuments` | `true` | Accept HTTPS URLs as `client_id` (CIMD) |
| `RequireApproval` | `false` | Every new self-registered client starts *pending* |
| `TrustedRedirectHosts` | `[]` | Extra HTTPS redirect hosts approved automatically (`host` or `*.example.com`); `vscode.dev` and `insiders.vscode.dev` are always trusted |
| `AllowPrivateNetworkMetadata` | `false` | Allow CIMD documents on private / loopback addresses (local development only) |
| `MetadataCacheHours` | `24` | How long a fetched metadata document is reused |

### Provider: one confidential client

The store redeems the provider's code itself, so each provider needs a **Web** (confidential) redirect URI and a
client secret. That is the **backend's** app registration (`ClientId`), not the SPA's (`SpaClientId`):

| Setting | Meaning |
| --- | --- |
| `AuthProviders:<name>:ClientId` | the backend's app, a confidential client. When it is empty, the SPA's app (`SpaClientId`) is used, which then needs a Web redirect URI and a secret |
| `AuthProviders:<name>:ClientSecret` | the secret of the `ClientId` app, sent as `client_secret_post`. Keep it in `appsettings.Development.json`, user secrets or the environment (`AuthProviders__AzureAd__ClientSecret`), never in git |
| `AuthProviders:<name>:Scopes` | the provider scopes. The store adds `openid offline_access` and never sends `resource` |

The dev IdP needs nothing: it is called in-process.

**Microsoft Entra ID**: on the backend's app registration (`ClientId`), open *Authentication*, add a **Web** platform with the
redirect URI `{CallbackUrl}`, for example `https://127.0.0.1:5443/oauth/callback` locally. Then open
*Certificates & secrets* and create a client secret for `ClientSecret`. The SPA's own registration (`SpaClientId`, platform *Single-page application*) keeps its
redirect URIs. Without `offline_access` consent, Entra returns no refresh token and grants last
`GrantLifetimeWithoutUpstreamRefreshHours`.

**Duende IdentityServer**: one confidential client.

```csharp
new Client
{
    ClientId = "mcp-store",
    ClientSecrets = { new Secret("<secret>".Sha256()) },
    AllowedGrantTypes = GrantTypes.Code,
    RequirePkce = true,
    AllowOfflineAccess = true,
    RedirectUris = { "https://store.example.com/oauth/callback" },
    AllowedScopes = { "openid", "profile", "email", "mcp-store" },
},
```

**Keycloak / other OIDC**: client authentication on, standard flow, valid redirect URI `{CallbackUrl}`.

## Client applications

| Kind | How it appears | Authentication at `/oauth/token` |
| --- | --- | --- |
| `dynamic` | `POST /oauth/register` (RFC 7591) | public, PKCE only |
| `metadata_document` | `client_id` is an HTTPS URL to a [Client ID Metadata Document](https://datatracker.ietf.org/doc/draft-ietf-oauth-client-id-metadata-document/); the store fetches it on first use and refreshes it every `MetadataCacheHours` | public, PKCE only |
| `manual` | an administrator creates it (*Admin → Applications → New application*), for example a company agent or a CI runner | optional client secret (`mcps_secret_…`, shown once), Basic or form |

**Which clients are approved automatically.** The store classifies each redirect URI:

| Redirect URI | Example | Result |
| --- | --- | --- |
| Loopback | `http://127.0.0.1:33418/callback`, `http://[::1]/cb` | trusted, matched on any port (RFC 8252) |
| Native (private-use scheme) | `vscode://vscode.github-authentication/did-authenticate`, `cursor://…` | trusted |
| Trusted HTTPS | `https://vscode.dev/redirect`, `TrustedRedirectHosts`, the CIMD document's own host | trusted |
| Other HTTPS | `https://agent.example.com/callback` | client starts **pending** until an administrator approves it |
| Anything else | `http://example.com`, `javascript:`, fragments, wildcards | registration rejected |

With `RequireApproval=true` every new dynamic / metadata document client is pending. A metadata document client
that adds an untrusted redirect URI goes back to pending.

**Administration (*Admin → Applications*).** Pending applications are listed first.

- **Approve** activates a pending application.
- **Block** stops sign-ins and refreshes, and immediately invalidates every access token already issued.
  **Unblock** reverses it.
- **Sign everyone out** revokes all grants of the application.
- **Delete** removes the application and its grants.

The REST API is `GET/POST /api/admin/oauth-clients`, `PUT /api/admin/oauth-clients/{id}/status`,
`POST /api/admin/oauth-clients/{id}/revoke` and `DELETE /api/admin/oauth-clients/{id}`, admins only.

## Security model

- **PKCE S256** is mandatory, authorization codes are **single use** and live 2 minutes, and redirect URIs are
  matched exactly (loopback: any port).
- **Confused deputy**: the consent page names the application, its site, the resource and the host the browser
  returns to. The form is protected by ASP.NET antiforgery (`SameSite=Strict` cookie) and the page sends
  `frame-ancestors 'none'`, so a malicious client cannot reuse a user's earlier consent silently.
- **Browser binding**: `POST /oauth/authorize` sets an `HttpOnly` cookie whose hash is sealed (Data Protection) in
  the `state` sent to the provider. `/oauth/callback` refuses a sign-in finished in another browser (login CSRF /
  code injection). This is why the callback host must equal the `Store:PublicUrl` host.
- **Chained authorization** of a gateway server is bound to the same browser cookie as the store sign-in, and
  "Connect my account" completes only for the signed-in user who started it. Each user's server tokens are encrypted,
  refreshed one at a time per user and server (refresh tokens rotate), and never returned or logged.
- **Upstream ID token** is validated like the SPA's (signature, issuer, audience, lifetime) plus the `nonce`.
- **Refresh tokens rotate** on every use. Presenting a used refresh token again (theft) revokes the whole grant,
  and replaying an authorization code revokes the grant it produced.
- **Upstream is re-checked on refresh**: the store redeems the provider refresh token it keeps (encrypted). A
  disabled account or revoked consent (`invalid_grant`) revokes the grant, and roles are refreshed from the new ID
  token.
- **Audience binding**: an access token works only on the endpoint it was issued for. It does not work on another
  gateway server or on the REST API.
- **Immediate revocation**: each request checks that the token's grant is active and its application is not
  blocked. Revoking or blocking takes effect at once, not at token expiry.
- **Visibility**: a gateway token still goes through `CatalogAccess`, so hidden servers answer 404.
- **CIMD fetches** are SSRF-guarded: HTTPS only, public IP addresses only (checked at connect time, so DNS
  rebinding cannot reach the private network), no redirects, 16 KB, 5 s.
- Secrets (refresh tokens, codes, client secrets) are stored **hashed** (SHA-256). Provider refresh tokens are
  **encrypted** with `ISecretProtector`. None of them is ever logged.
- Website sign-in (`POST /api/auth/{provider}/token`): when the browser's access token was issued for the store's
  backend app (Entra ID with `ClientSecret`, or the dev IdP), the backend exchanges it once (On-Behalf-Of) for its own
  refresh token, kept encrypted in `provider_sign_ins` (one per user and provider) so that On-Behalf-Of and token
  exchange work from the website. Best effort (never fails the sign-in); removed by `POST /api/auth/logout` and dropped
  when the provider refuses to renew it.
- Caller's own provider token on the gateway: a request authenticated by a provider scheme (kind `jwt`: signature,
  issuer, audience = the backend app, lifetime already checked) carries its token to On-Behalf-Of for that request only
  (an `AsyncLocal`, like forwarded client headers), and only for the user it was resolved to and before it expires. It
  is exchanged as the assertion when it was issued for the backend app (Entra ID with `ClientSecret`, or the dev IdP);
  otherwise the stored sign-ins are used. Never stored or logged; store sessions, store OAuth tokens and personal
  access tokens are never treated as provider tokens.

## Code map

| Layer | Files |
| --- | --- |
| Domain | `Entities/OAuthClientEntity.cs`, `OAuthGrantEntity.cs`, `OAuthAuthorizationCodeEntity.cs`, `OAuthRefreshTokenEntity.cs` |
| Application (`OAuth/`) | `OAuthClientRegistry` (DCR, CIMD, client authentication), `OAuthAuthorizationService` (authorize, consent, callback, chaining via `Services/UserConnectionFlow`), `OAuthTokenService` (code, refresh, revoke, grant checks), `OAuthClientAdminService`, `RedirectUriPolicy`, `OAuthPrimitives` (PKCE, tokens, scopes, resources) |
| Abstractions | `IUpstreamIdentity` (provider sign-in), `IMcpAccessTokenIssuer`, `IClientMetadataDocumentFetcher` |
| Infrastructure | `OAuth/ClientMetadataDocumentFetcher.cs` (SSRF-guarded HTTP client), `Persistence/Configurations/OAuthConfigurations.cs` |
| Api | `OAuth/OAuthController.cs`, `OAuthPages.cs`, `OAuthErrorFilters.cs`, `UpstreamIdentity.cs`, `AuthorizationServerMetadata.cs`; `Authentication/McpAccessTokens.cs` (`McpAccess` scheme), `StoreSigningKey.cs` |
| Tests | `Api.Tests/OAuthServerTests.cs` (end to end through `OAuthFlow`), `Api.Tests/UserConnectionTests.cs` (against `FakeOAuthServer`), `Application.Tests/OAuthRulesTests.cs` |

## Troubleshooting

- **VS Code still goes to Entra directly / AADSTS9010010** ("resource parameter doesn't match the requested
  scopes"): VS Code cached the old metadata. Run the command *Authentication: Remove Dynamic Authentication Providers*,
  remove the old entry, and restart the server. The store never sends `resource` to Entra.
- **"Unknown application: the store could not download this application's client metadata document"**: the
  client (VS Code, Claude Code…) uses its HTTPS URL as `client_id` and the store must download that JSON document.
  The API log shows why it failed (`Client metadata document on <host> could not be fetched: …`).
  - **Behind a corporate proxy**, give the API the proxy (`HTTPS_PROXY=http://proxy:8080`, or the Windows system
    proxy). The proxy may be on a private address; the client's own host must still be public.
  - **No outbound internet access** from the API server: set `OAuthServer:ClientIdMetadataDocuments=false`. The
    store then stops advertising metadata documents, and clients register themselves with dynamic client
    registration instead (no download needed).
- **AADSTS50011** (redirect URI mismatch): add `{CallbackUrl}` as a **Web** redirect URI (not SPA), exact case and
  port.
- **AADSTS7000218 / invalid_client at the provider**: `ClientSecret` is missing or expired.
- **"is waiting for an administrator's approval"**: approve it in *Admin → Applications*, or add its redirect
  host to `OAuthServer:TrustedRedirectHosts`.
- **"This sign-in was started in another browser"**: the callback host differs from `Store:PublicUrl` (for
  example `localhost` against `127.0.0.1`), or cookies are blocked.
- **401 "The access token was issued for another resource"**: the client reused a `/mcp` token on a gateway
  server (or the reverse). A client must get one token per resource.
