# Gateway client sample (On-Behalf-Of from a client app's own token)

A small console app with **its own Microsoft Entra ID app registration**. It signs the user in for the store's backend
API, then calls an MCP Store gateway URL with that token. The gateway exchanges it On-Behalf-Of for the MCP server's
API, so the user needs no store sign-in, MCP client grant or website sign-in:

```
GatewayClient ──token for api://<store backend>/<scope>──▶ MCP Store gateway ──On-Behalf-Of──▶ Entra ──▶ MCP server
```

It is a public client (no secret): Authorization Code + PKCE with a loopback redirect (`http://127.0.0.1:{port}`) in
the system browser. With a Microsoft session already open in the browser and the app pre-authorized on the store's API,
the sign-in completes by itself, with no prompt. It then lists the server's tools and calls `whoami` (from
[samples/EntraMcpServer](../EntraMcpServer/README.md)), which shows the user's identity and `azp` = the store's
backend app (the app that did the exchange).

## 1. App registration (once per tenant)

```bash
STORE_BACKEND_APP=<AuthProviders:AzureAd:ClientId>
SCOPE_ID=$(az ad app show --id $STORE_BACKEND_APP --query "api.oauth2PermissionScopes[0].id" -o tsv)   # e.g. Api.Access
CLIENT=$(az ad app create --display-name "MCP Store sample - gateway client" --sign-in-audience AzureADMyOrg \
  --is-fallback-public-client true --public-client-redirect-uris http://127.0.0.1 --query appId -o tsv)
az ad app permission add --id $CLIENT --api $STORE_BACKEND_APP --api-permissions $SCOPE_ID=Scope
az ad sp create --id $CLIENT
echo "ClientId: $CLIENT"
```

Then either pre-authorize the client on the store's backend app (no consent prompt for anyone): in the portal, the
backend app → *Expose an API → Add a client application* → the client id, scope checked; or grant admin consent on the
client app (`az ad app permission admin-consent --id $CLIENT`), or let each user consent at their first sign-in.

The gateway accepts the token only when its audience is the store's backend app: with v2 tokens
(`requestedAccessTokenVersion: 2` on the backend app) that is its app id, the store's `AzureAd:Audience`; with v1
tokens it is the Application ID URI the client asked for (`api://<backend id>` is accepted automatically, a custom
URI goes in `AzureAd:AcceptedAudiences`). The backend app also needs its permission on the MCP server (see the Entra
sample's step 1).

## 2. Run it

The store runs with the Entra sample server published, its **Connection** set to *Act as each user → On-Behalf-Of*
and the gateway proxy on. Copy `appsettings.Development.example.json` to `appsettings.Development.json` (git-ignored),
fill in the tenant, this client id, the store API scope and the server's gateway URL, then:

```bash
dotnet run --project samples/GatewayClient
```

```
Signed in as Ada Lovelace (ada@contoso.com)
Token for the store: aud=<store backend app id> azp=<this client id> scp=Api.Access ver=2.0
Connected to Entra sample MCP server ...
Tools: whoami, greet

whoami:
{ "name": "Ada Lovelace", ..., "clientApplicationId": "<store backend app id>" }
```

Settings can also be given on the command line (`--GatewayUrl http://127.0.0.1:5080/gateway/<slug>/mcp --Tool greet`)
or as `GATEWAYCLIENT_`-prefixed environment variables.

| Error | Fix |
|---|---|
| `AADSTS65001` at sign-in | The client app has no consented permission on the store's API: pre-authorize it or grant consent (step 1). |
| `401` from the gateway | The token's audience is not the store's backend app (wrong `Scope`, or v1 tokens with a custom Application ID URI missing from `AcceptedAudiences`). |
| `404` from the gateway | The user cannot see the server, or its gateway is off. See the note on store accounts below. |
| `409 On-Behalf-Of was refused` | The store's backend app has no consented permission on the MCP server's API. |

**Store accounts.** Entra ID's `sub` differs per application, so the store identifies Entra users by `oid` (their
object id in the tenant): this app's token and the store website reach the same store account. Accounts created
before were keyed by `sub`; each is moved to its `oid` the first time the user signs in again.
