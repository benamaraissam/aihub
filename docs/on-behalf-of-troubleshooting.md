# Troubleshooting On-Behalf-Of with Microsoft Entra ID

A checklist for making MCP Store's gateway reach an Entra ID protected MCP server **as the signed-in user**
(On-Behalf-Of, OBO) in an enterprise tenant. It is written so that it can be handed as is to an AI assistant or an
administrator. How it works and what to configure: [on-behalf-of.fr.md](on-behalf-of.fr.md) (French) and the
[README](../README.md#remote-server-connections).

> **For an AI assistant helping with this:** go through the steps in order and ask for the log lines named in each
> step. Never ask for or accept a client secret, a password, or a raw access / refresh token: ask for the *decoded
> claims* listed in step 3 instead (`aud`, `iss`, `azp`, `scp`, `ver`, `tid`, `exp`). Entra's `trace_id` and
> `correlation_id` are safe to share and let an administrator find the request in the tenant's sign-in logs.

## 1. Turn on the diagnostics

Add to the API's configuration (`appsettings.Production.json`, or the equivalent environment variables
`Serilog__MinimumLevel__Override__<category>=<level>`) and restart:

```json
{
  "Serilog": {
    "MinimumLevel": {
      "Default": "Information",
      "Override": {
        "McpStore.Api.Authentication": "Information",
        "McpStore.Api.OAuth.UpstreamIdentity": "Information",
        "McpStore.Application.Services.ConnectionCredentials": "Information",
        "McpStore.Api.Mcp.Gateway": "Debug"
      }
    }
  }
}
```

None of these logs contain a token, a secret, or a user's personal claims; they contain app ids, issuers, audiences,
scopes, the store's user id (a GUID) and Entra's error codes.

| Log message starts with | Level | Meaning |
|---|---|---|
| `Sign-in provider <name> (AzureAd): issuer …, ClientId (backend) …, SpaClientId …, accepted audiences …, Scopes …, ClientSecret set/not set, accepted issuers …` | Info, at startup | The effective configuration. Check every value against step 2. |
| `… On-Behalf-Of from the website sign-in is available` / `… is not available: <problem>` | Info / Warn, at startup | Whether the configuration allows OBO from the website sign-in, and why not. |
| `… Scopes asks for api://…, which is not an accepted audience` | Warn, at startup | v1 tokens would carry that Application ID URI as `aud` and be refused: add it to `AcceptedAudiences` (step 2). |
| `Bearer token rejected by provider … : <reason>. Token iss=… aud=… azp=… ver=… exp=…; expected issuers …, audience …` | Warn | The API refused a token (401). Compare the token's values with the expected ones. |
| `No sign-in provider accepts the bearer token's issuer …` | Warn | A token from another tenant, a v1 issuer not configured, or another identity provider. |
| `Gateway <slug>: caller <id> signed in with a <kind> token; provider token for On-Behalf-Of: …` | Debug | How the caller reached the gateway: `jwt` (an Entra token), `oauth` (store OAuth, MCP clients), `session` (website), `pat`. |
| `On-Behalf-Of for gateway server <slug>, user <id>: assertion from the <source>` | Info | Which sign-in the gateway exchanges: the caller's own token, an MCP client sign-in, or the website sign-in. |
| `Caller's token not used for On-Behalf-Of at … : <reason>` | Info | A caller's Entra token could not be the assertion (usually: issued for another app). |
| `Website sign-in at … kept for On-Behalf-Of` / `… not kept …: <reason>` | Info / Warn | Whether signing in to the website stored a renewable sign-in for OBO. |
| `… no organization sign-in to exchange` | Warn | Nothing to exchange for that user: the caller gets `409`. |
| `Provider … refused a <grant> token request: <error> (<description>) error_codes=[…] trace_id=… correlation_id=…` | Warn | Entra refused a request. `<grant>` says which step: `authorization_code` (sign-in), `refresh_token` (renewing a stored sign-in), `on_behalf_of` (the exchange). The `AADSTS` code is in step 5. |
| `On-Behalf-Of at … : token for aud=… scope '…', expires in …s` | Info | The exchange worked; `aud` must be the MCP server's app. |
| `Token endpoint … unreachable` / `Discovery document … could not be loaded` | Warn | The API cannot reach Entra ID (network, proxy, TLS): step 6. |
| `Account … now keyed by its Entra object id (oid)` | Info | A store account created before this version was found by its former per-app `sub` and moved to the `oid`. |

## 2. Check the configuration

The startup line `Sign-in provider … (AzureAd)` must show:

| Setting | Must be | Typical mistake |
|---|---|---|
| `ClientId (backend)` | The **backend** app registration (confidential, with a secret). | The SPA's id: the SPA has no secret and cannot do OBO. |
| `SpaClientId` | The **browser** app registration (SPA platform). | Same as `ClientId`: the website sign-in then cannot be exchanged. |
| `ClientSecret` | `set`. | Missing in the deployed environment (only in a local file), or expired in Azure (`AADSTS7000222`). |
| accepted audiences | The backend app's id (GUID) and `api://<its id>` (added automatically when `Audience` is set), plus its custom Application ID URI if the backend app issues **v1** tokens (`AcceptedAudiences`). | A custom URI such as `api://mcp-store` missing while tokens are v1: 401 "Token audience is not accepted". |
| `Scopes` | Contains a scope of the backend's API, e.g. `api://<backend>/Api.Access`. | Only `openid profile email`: the browser's token is then for Microsoft Graph, not the backend. |
| issuer | `https://login.microsoftonline.com/<tenant id>/v2.0`; the v1 issuer `https://sts.windows.net/<tenant id>/` is accepted too when `TenantId` is set. | Another tenant id, or `common`/`organizations` (then list the tenant's issuers in `AcceptedIssuers`). |

Also: `OAuthServer:CallbackUrl` (default `{Store:PublicUrl}/oauth/callback`) must be the public HTTPS address of the API
as users' browsers see it, and be registered on the backend app.

## 3. Find which path fails, and look at the tokens

| Path | How to test | Assertion |
|---|---|---|
| Website | Sign out of the store, sign in again, then **Test connection** on the server's page. | The website sign-in, exchanged once at sign-in. |
| MCP client | VS Code / Claude Code connected to `…/gateway/<slug>/mcp`, signing in with Microsoft. | The MCP client's sign-in through the backend app. |
| Client app | An app with its own registration calling the gateway with its own Entra token (see [samples/GatewayClient](../samples/GatewayClient/README.md)). | The caller's token itself. |

Decode tokens **locally** (do not paste tokens into websites):

```bash
# Prints the claims of a JWT (header.payload.signature) without sending it anywhere.
python3 -c 'import sys,json,base64; p=sys.argv[1].split(".")[1]; print(json.dumps(json.loads(base64.urlsafe_b64decode(p+"="*(-len(p)%4))), indent=1))' "$TOKEN" \
  | grep -E '"(aud|iss|azp|appid|scp|roles|ver|tid|exp)"'
```

| Token | Expected claims |
|---|---|
| Browser / client app → store | `aud` = backend app id, `ver` = `2.0`, `iss` = `https://login.microsoftonline.com/<tenant>/v2.0`, `scp` contains the backend's scope. |
| Gateway → MCP server (shown by the server, e.g. `whoami` in the sample) | `aud` = MCP server app (id or `api://…`), `scp` = its scope (e.g. `access_as_user`), `azp` = backend app id. |

### Token version (v1 / v2)

The version of an access token is chosen by the app registration **of the API it is for** (its manifest's
`requestedAccessTokenVersion`: `2` = v2, `null` or `1` = v1), not by the client. Both work with the store:

| | v1 (`ver` = `1.0`) | v2 (`ver` = `2.0`) |
|---|---|---|
| `iss` | `https://sts.windows.net/<tenant>/` | `https://login.microsoftonline.com/<tenant>/v2.0` |
| `aud` | the Application ID URI the client asked for (`api://…`) | the app id (GUID) |
| client app | `appid` | `azp` |
| store needs | that URI among the accepted audiences: `api://<backend id>` is automatic, a custom one goes in `AcceptedAudiences` | nothing (`Audience` = the backend app id) |

The store keys Entra users by the provider's issuer and `oid`, so v1 and v2 tokens of a user reach the same account
(accounts created earlier from v1 tokens are moved on their next sign-in). On-Behalf-Of accepts a v1 or v2 assertion.
The token the MCP server receives has the version of **the MCP server's** app registration: the server must accept
that version (the sample accepts both issuers and both audience forms).

## 4. Check the app registrations

| App | Check |
|---|---|
| Backend | *Expose an API*: Application ID URI and a delegated scope; manifest `requestedAccessTokenVersion` 2 (recommended) or v1 with its URI in `AcceptedAudiences` (see *Token version*). *Certificates & secrets*: a valid secret, the same as the deployed `ClientSecret`. *Authentication*: Web redirect URI = `OAuthServer:CallbackUrl`. *API permissions*: the MCP server's scope (e.g. `access_as_user`), **admin consent granted** (green check). |
| SPA | *Authentication*: SPA redirect `https://<store web>/auth/callback/AzureAd`. *API permissions*: the backend's scope, consented. |
| MCP server | *Expose an API*: its scope; the server must accept the token version its manifest sets (`requestedAccessTokenVersion`). Enterprise application exists in the tenant (service principal). |
| Client app (if any) | *API permissions*: the backend's scope, consented, **or** listed in the backend's *Expose an API → Authorized client applications*. Public client redirect `http://127.0.0.1` for desktop apps. |
| Enterprise applications | If *Assignment required* is on for the backend or the MCP server, the users (or their groups) must be assigned. |
| Conditional Access | Policies requiring MFA, compliant devices or locations also apply to OBO. The exchange cannot show a prompt: the user must satisfy them at sign-in (the store website, the MCP client, or the client app). Check the sign-in logs for "Interrupted" / "Failure" with a Conditional Access tab. |
| Guest users (B2B) | Guests sign in to the resource tenant; the issuer and `oid` are the resource tenant's. Guests may need explicit consent or assignment. |

Grant admin consent from the portal (*API permissions → Grant admin consent for <tenant>*) or with
`az ad app permission admin-consent --id <backend app id>`; it needs a Global / Cloud Application / Application
Administrator role.

## 5. Entra error codes

Codes appear in the store's error message and in the `Provider … refused …` log (with `trace_id` / `correlation_id`).

| Code | Meaning | Fix |
|---|---|---|
| `AADSTS65001` | Consent missing. | Grant admin consent: backend app → MCP server scope (exchange), or client app → backend scope (client sign-in). |
| `AADSTS7000215` | Invalid client secret. | Wrong secret, or a sign-in obtained by another app (e.g. the SPA, before the backend app was configured): sign out and in again. |
| `AADSTS7000222` | Client secret expired. | Create a new secret, update `ClientSecret`. |
| `AADSTS50011` | Redirect URI mismatch. | Register the exact `OAuthServer:CallbackUrl` (Web) / SPA callback; check the public URL behind the reverse proxy. |
| `AADSTS70011` | Invalid scope. | The connection's scope must be `api://<server app>/<scope>` or `api://<server app>/.default`. |
| `AADSTS500011` | Resource principal not found. | The MCP server app has no service principal in this tenant (`az ad sp create --id <app id>`), or the identifier URI is wrong. |
| `AADSTS700016` | Application not found in the directory. | Wrong `ClientId` or tenant. |
| `AADSTS50013` | Assertion invalid. | The token exchanged is not for the backend app (`aud`), is from another tenant, or expired. See step 3. |
| `AADSTS50076`, `AADSTS50079`, `AADSTS53003` | Conditional Access / MFA. | Satisfy the policy at sign-in, or have the policy exclude the backend app if appropriate (security decision). |
| `AADSTS50105` | User not assigned to the application. | Assign the user or group in Enterprise applications. |
| `AADSTS50020` | User from another identity provider / tenant. | Sign in with an account of the tenant, or invite as guest. |
| `invalid_grant` (other codes) | Stored sign-in revoked, expired or password changed. | Sign in again; the store asks for it and drops the stored website sign-in. |

## 6. Network and hosting

| Check | Why |
|---|---|
| Outbound HTTPS from the API to `login.microsoftonline.com` (and the MCP server). | All exchanges are server to server. A corporate proxy is used by .NET when `HTTPS_PROXY` / `HTTP_PROXY` (and `NO_PROXY`) are set for the API's process or container. |
| TLS inspection | If a proxy re-signs TLS, its root CA must be trusted inside the API container; otherwise the log shows `unreachable: The SSL connection could not be established`. |
| Reverse proxy / ingress | `Store:PublicUrl` and `OAuthServer:CallbackUrl` must be the external HTTPS addresses. |
| Several API instances | Share the Data Protection key ring (stored refresh tokens and secrets are encrypted with it); otherwise another instance cannot read them and users are asked to sign in again. On-Behalf-Of tokens are cached in memory per instance: that is fine. |
| Clock | Token lifetimes are checked with a small skew (`Auth:ClockSkewSeconds`); keep servers on NTP. |
| MCP server | Accepts v2 tokens with `aud` = its app id or `api://<id>`, issuer `https://login.microsoftonline.com/<tenant>/v2.0`, and requires its delegated scope (`scp`). An app-only token (no `scp`) is refused by design. |

## 7. What to send when asking for help

1. The startup lines `Sign-in provider … (AzureAd)` and `… On-Behalf-Of …`.
2. Which path fails (website, MCP client, client app), the HTTP status and the message shown.
3. The log lines from the same minute: `Bearer token rejected`, `assertion from the …`, `not used`, `not kept`,
   `no organization sign-in`, `refused a … token request` (with `error_codes`, `trace_id`, `correlation_id`).
4. The decoded claims of the token sent to the store (step 3), never the token itself.
5. For an administrator: the Entra sign-in log entry found by `correlation_id` (*Microsoft Entra admin center →
   Monitoring → Sign-in logs*, user sign-ins interactive and **non-interactive**; the exchange is non-interactive).
