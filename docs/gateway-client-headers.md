# Per-user headers through the gateway

Some remote MCP servers are not protected by OAuth but by values each user sends in HTTP headers, for example a
personal access token and an organization URL:

```
PAT: <the user's personal access token>
OrganisationURL: https://dev.azure.com/contoso
```

The store can put such a server behind its gateway (`/gateway/<slug>/mcp`). Users then sign in to the store with
OAuth as usual, and the gateway forwards **their own** header values to the server, request by request. The store
never stores or logs these values.

```
VS Code ──(Authorization: store sign-in, PAT, OrganisationURL)──▶ store gateway ──(PAT, OrganisationURL)──▶ MCP server
```

## The issue that was fixed (commit 10e1bb3)

**Symptom:** the header was declared on the server, but the server never received it through the gateway.

**Cause:** the store builds a client configuration in two places, and only one of them included the headers:

| Where the user installed the server from | Headers in the generated config |
|---|---|
| Server page → **Install** tab (VS Code `mcp.json`, Claude Code CLI, Cursor…) | yes: VS Code prompts for each value |
| **Marketplace** plugin (VS Code `chat.plugins.marketplaces`, Claude Code `/plugin`) | **none**, before the fix |

For a server behind the gateway, the marketplace plugin's `mcpServers` block held only the gateway URL. The
client therefore sent no `PAT` header, the gateway had nothing to forward, and the server refused the call.

The gateway's forwarding itself was correct. A new integration test runs a server that requires a key in a custom
header and confirms the gateway forwards it on stateless calls and on VS Code-style sessions (initialize, then
requests on the session).

**Fix:**

- Marketplace plugins of gateway servers now contain the declared headers. A plugin cannot prompt the user, so each
  value comes from an environment variable named after the header, and the plugin README lists them:

  ```json
  "mcpServers": {
    "my-server": {
      "type": "http",
      "url": "https://store.contoso.com/gateway/my-server/mcp",
      "headers": { "PAT": "${PAT}", "OrganisationURL": "${ORGANISATIONURL}" }
    }
  }
  ```

  Variable name = header name in capitals, every character other than a letter or digit replaced by `_`
  (`X-PAT` → `X_PAT`).
- The gateway logs a **warning** naming the declared headers a caller did not send (names only, never values):

  ```
  Gateway my-server: caller 3f2c… did not send the declared header(s) OrganisationURL (received: PAT). …
  ```

  With the `McpStore.Api.Mcp.Gateway` category at `Debug`, it also logs the headers it forwards.

## Setting up a server with per-user headers

1. **Declare the headers on the server's latest version** (Edit → version → Headers), one line per header. The value
   is only a hint shown to users:

   | Name | Value |
   |---|---|
   | `PAT` | `<your personal access token>` |
   | `OrganisationURL` | `<https://dev.azure.com/your-org>` |

2. **Turn on the gateway** for the server (admin → Gateway). Do not set these header names as admin gateway headers,
   and do not use an API-key connection with the same header name: a value the store provides always wins, and the
   header is then no longer asked from users.
3. **Users configure their client** in one of these ways.

   **From the Install tab (recommended for VS Code):** copy the VS Code config. VS Code asks for each value once and
   keeps it in its secret storage:

   ```json
   {
     "servers": {
       "my-server": {
         "type": "http",
         "url": "https://store.contoso.com/gateway/my-server/mcp",
         "headers": {
           "PAT": "${input:my-server-pat}",
           "OrganisationURL": "${input:my-server-organisationurl}"
         }
       }
     },
     "inputs": [
       { "type": "promptString", "id": "my-server-pat", "description": "PAT for my-server", "password": true },
       { "type": "promptString", "id": "my-server-organisationurl", "description": "OrganisationURL for my-server", "password": true }
     ]
   }
   ```

   **From the marketplace:** set the environment variables, then start VS Code or Claude Code from that environment:

   ```bash
   export PAT='…'
   export ORGANISATIONURL='https://dev.azure.com/contoso'
   ```

   **Claude Code CLI:**

   ```bash
   claude mcp add --transport http my-server https://store.contoso.com/gateway/my-server/mcp --header "PAT: …" --header "OrganisationURL: https://dev.azure.com/contoso"
   ```

On the first connection the client signs in to the store (OAuth). The headers travel next to the store's sign-in and
are forwarded to the server on every request.

## Rules

- Only headers **declared on the latest version** are forwarded; any other header the client sends is dropped.
- A header called `Authorization` is the exception, because the client's `Authorization` carries the store sign-in:
  the client sends it as `X-Upstream-Authorization` and the gateway forwards it as `Authorization`. Custom names
  such as `PAT` are sent as they are.
- Transport and session headers (`Host`, `Content-Type`, `Mcp-Session-Id`, `Cookie`…) are never forwarded.
- As soon as a server has declared headers, the gateway keeps one upstream session **per user**, so one user's values
  never serve another user.
- Values containing a line break are ignored.

## Troubleshooting

Deployed behind nginx in Kubernetes? Follow [gateway-debugging.md](gateway-debugging.md) to find which hop drops the
headers. Otherwise, check the API log first.

**Warning `did not send the declared header(s) …`:** the header did not reach the store.

1. Is the client config sending it, under the exact declared name? With the Install tab's config, check `mcp.json`.
   With a marketplace plugin, check that the environment variable is set in the environment VS Code was started from.
2. Is something in front of the store removing it?
   - nginx and the NGINX ingress controller silently drop headers containing `_` unless
     `underscores_in_headers on` (ingress: `enable-underscores-in-headers: "true"`) is set. Prefer names with `-`.
   - Application Gateway rewrite rules, API Management policies and WAFs can strip unknown headers.

**No warning, but the server still refuses:** the store received the header.

1. Turn on `Debug` for `McpStore.Api.Mcp.Gateway` and look for `forwarding the header(s) …`.
2. Check the header is declared on the **latest** version.
3. Check the store does not provide the same header itself (admin gateway header, API-key connection).
4. Check the value: the server refuses an expired PAT or a wrong organization URL like any other request.
