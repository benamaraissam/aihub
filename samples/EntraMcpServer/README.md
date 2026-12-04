# Entra sample MCP server (On-Behalf-Of target)

A small remote MCP server protected by Microsoft Entra ID, to try MCP Store's gateway with
**Connection → Act as each user → On-Behalf-Of**. It only accepts access tokens issued for its own API
(`api://<client-id>/access_as_user`), and its tools show who called it:

| Tool | Returns |
|---|---|
| `whoami` | name, username, object id, tenant, scopes and `azp` (the app that obtained the token) from the access token it received |
| `greet` | a greeting with the signed-in user's name |

Through the gateway, `whoami` shows **your** name and object id, and `azp` is the store's Entra app: the gateway
exchanged your store sign-in for a token of this API (On-Behalf-Of). The server never sees the store's token.

It publishes [protected resource metadata](https://datatracker.ietf.org/doc/html/rfc9728)
(`/.well-known/oauth-protected-resource/mcp`) and answers `401` with `WWW-Authenticate: Bearer resource_metadata=…`,
so the store's **Discover** fills in the Entra endpoints and the scope.

## 1. App registration (once per tenant)

The server needs its own app registration: an API with one delegated scope, with the store's app
**pre-authorized** so On-Behalf-Of works without a consent prompt and without changing the store's app registration.
No client secret: the server only validates tokens.

```bash
STORE_APP=<client id of the store's Entra app (AuthProviders:AzureAd:ClientId)>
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
az rest --method PATCH --url "https://graph.microsoft.com/v1.0/applications/$OBJ" --headers Content-Type=application/json --body "{
  \"api\": { \"preAuthorizedApplications\": [{ \"appId\": \"$STORE_APP\", \"delegatedPermissionIds\": [\"$SCOPE\"] }] } }"
az ad sp create --id $APP
echo "ClientId: $APP"
```

In the portal the same is: *App registrations → New registration* (single tenant) → *Expose an API*: Application ID URI
`api://<client-id>`, scope `access_as_user` (Admins and users) → *Add a client application*: the store's client id with
that scope → *Manifest*: `"requestedAccessTokenVersion": 2`.

Instead of pre-authorizing, you can give the store's app the delegated permission (*API permissions → My APIs*) and
grant admin consent.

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

On-Behalf-Of needs the user's organization sign-in from an MCP client (the store keeps that Entra refresh token);
a personal access token gets a `409` asking for it.

Common Entra errors, shown in the gateway's error:

| Error | Fix |
|---|---|
| `AADSTS65001` (consent required) | The store's app is not pre-authorized for the scope (step 1), or grant admin consent. |
| `AADSTS50013` / invalid assertion | The user signed in to the store through another provider or tenant: On-Behalf-Of works only for Entra ID in the store's tenant. |
| `401` from the server, `invalid_token` | Wrong `Entra:ClientId` / `Entra:TenantId`, or the app still issues v1 tokens (`requestedAccessTokenVersion` must be 2). |
