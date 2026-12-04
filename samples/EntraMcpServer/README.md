# Entra sample MCP server (On-Behalf-Of target)

A small remote MCP server protected by Microsoft Entra ID, to try MCP Store's gateway with
**Connection → Act as each user → On-Behalf-Of**. It only accepts access tokens issued for its own API
(`api://<client-id>/access_as_user`), and its tools show who called it:

| Tool | Returns |
|---|---|
| `whoami` | name, username, object id, tenant, scopes and `azp` (the app that obtained the token) from the access token it received |
| `greet` | a greeting with the signed-in user's name |

Through the gateway, `whoami` shows **your** name and object id, and `azp` is the store's backend app: the gateway
exchanged your store sign-in for a token of this API (On-Behalf-Of). The server never sees the store's token.

It publishes [protected resource metadata](https://datatracker.ietf.org/doc/html/rfc9728)
(`/.well-known/oauth-protected-resource/mcp`) and answers `401` with `WWW-Authenticate: Bearer resource_metadata=…`,
so the store's **Discover** fills in the Entra endpoints and the scope.

## 1. App registration (once per tenant)

The server needs its own app registration: an API with one delegated scope. The permission to call it goes on the
store's **backend** app (`AuthProviders:AzureAd:ClientId`, the app that redeems sign-ins and holds the client secret),
not on the browser app (`SpaClientId`): On-Behalf-Of is done by the backend with its own credentials. No client secret
for the server: it only validates tokens.

```bash
STORE_BACKEND_APP=<AuthProviders:AzureAd:ClientId>
APP=$(az ad app create --display-name "MCP Store sample - Entra MCP server" --sign-in-audience AzureADMyOrg --query appId -o tsv)
OBJ=$(az ad app show --id $APP --query id -o tsv)
SCOPE=$(uuidgen | tr A-Z a-z)
az rest --method PATCH --url "https://graph.microsoft.com/v1.0/applications/$OBJ" --headers Content-Type=application/json --body "{
  \"identifierUris\": [\"api://$APP\"],
  \"api\": { \"requestedAccessTokenVersion\": 2, \"oauth2PermissionScopes\": [{
    \"id\": \"$SCOPE\", \"value\": \"access_as_user\", \"type\": \"User\", \"isEnabled\": true,
    \"adminConsentDisplayName\": \"Use the sample MCP server as the signed-in user\",
    \"adminConsentDescription\": \"Lets the app call the sample MCP server's tools on behalf of the signed-in user.\",
    \"userConsentDisplayName\": \"Use the sample MCP server as you\",
    \"userConsentDescription\": \"Lets the app call the sample MCP server's tools on your behalf.\" }] } }"
az ad sp create --id $APP
# Delegated permission on the store's backend app, then admin consent (an administrator)
az ad app permission add --id $STORE_BACKEND_APP --api $APP --api-permissions $SCOPE=Scope
az ad app permission admin-consent --id $STORE_BACKEND_APP
echo "ClientId: $APP"
```

In the portal: *App registrations → New registration* (single tenant) → *Expose an API*: Application ID URI
`api://<client-id>`, scope `access_as_user` → *Manifest*: `"requestedAccessTokenVersion": 2`. Then on the store's
backend app: *API permissions → Add a permission → My APIs →* this app → `access_as_user` → *Grant admin consent*.

The store must run with separate apps for the browser and the backend, and the browser sign-in must ask for a token of
the backend's API, which is the On-Behalf-Of assertion:

```json
"AuthProviders": { "AzureAd": {
  "SpaClientId": "<browser app>",
  "ClientId": "<backend app>",
  "ClientSecret": "<backend app secret>",
  "Audience": "<backend app id>",
  "Scopes": "openid profile email api://<backend app>/<its scope>"
} }
```

The backend app also needs the store's sign-in callback (`OAuthServer:CallbackUrl`, default `{PublicUrl}/oauth/callback`)
as a *Web* redirect URI: MCP clients sign in through it, and that sign-in is what the store exchanges.

## 2. Run it

Copy `appsettings.Development.example.json` to `appsettings.Development.json` (git-ignored) and fill in your tenant id and
the client id from step 1, then:

```bash
dotnet run --project samples/EntraMcpServer        # http://127.0.0.1:5090/mcp
```

`PublicUrl` (default `http://127.0.0.1:5090`) is the address written in the resource metadata; set it when the server
runs behind another host name.

## 3. Add it to the store

1. Publish a server with the remote **Streamable HTTP** URL `http://127.0.0.1:5090/mcp` and get it approved.
2. On its **Connection** tab: **Discover**. The store sees Entra ID in its own tenant and suggests **Act as each user**
   with **On-Behalf-Of** and the scope `api://<client-id>/access_as_user`. Turn on the gateway proxy and save.
3. Connect an MCP client (VS Code, Claude Code, …) to the server's gateway URL
   (`http://127.0.0.1:5080/gateway/<slug>/mcp`) and sign in with Microsoft. Call `whoami`.

On-Behalf-Of needs the user's organization sign-in: from an MCP client or the store website (the store keeps that
Entra refresh token), or the caller's own Entra token. A client app with its own registration can call the gateway
with a token it got for the store's backend API (delegated permission `api://<backend app>/<its scope>` on the client
app, with consent); the gateway exchanges that token directly: see [samples/GatewayClient](../GatewayClient/README.md). A personal access token gets a `409` asking for a
sign-in.

Common Entra errors, shown in the gateway's error:

| Error | Fix |
|---|---|
| `AADSTS65001` (consent required) | The store's backend app has no consented permission for the scope: add it and grant admin consent (step 1). |
| `AADSTS50013` / invalid assertion | The user signed in to the store through another provider or tenant: On-Behalf-Of works only for Entra ID in the store's tenant. |
| `401` from the server, `invalid_token` | Wrong `Entra:ClientId` / `Entra:TenantId`. The server accepts v1 and v2 tokens (issuer `sts.windows.net` or `…/v2.0`, `aud` = its id or `api://<id>`); with v1 tokens and a custom Application ID URI, add it to `ValidAudiences` in `Program.cs`. |
