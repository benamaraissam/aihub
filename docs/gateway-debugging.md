# Debugging the gateway in Kubernetes (nginx)

Use this guide when an MCP server behind the store gateway works locally but not once deployed, typically behind an
nginx ingress. It is written so that a platform team (or their AI assistant) can follow it step by step.

A gateway call crosses two hops, and a header or a response can be lost on either one:

```
                    hop 1                                  hop 2
MCP client ──▶ nginx ingress ──▶ store API pod ──▶ (egress proxy / ingress) ──▶ MCP server
 VS Code        may drop headers    gateway         may drop headers or block     checks PAT, OrganisationURL…
                or buffer SSE
```

The goal is to find **which hop** fails, then fix that hop. For how per-user headers are declared and configured,
see [gateway-client-headers.md](gateway-client-headers.md).

## 0. Before you start

- Deploy a version that includes commit `10e1bb3` or later. It adds the log line that tells you whether the headers
  reached the store.
- Get a **store personal access token** (`mcps_…`, *Dashboard → Access tokens*) for a user who can see the server.
  The tests below use it as `Authorization`, so you don't need an OAuth sign-in in `curl`.
- Note the server's **slug** (the last part of its gateway URL `/gateway/<slug>/mcp`) and the header names it
  declares (for example `PAT`, `OrganisationURL`).
- Use port `18080` (or any free port) for port-forwards.

## 1. Turn on the diagnostics

Add these overrides to the API configuration (environment variables in the Helm values), then restart the pod:

```yaml
env:
  - { name: Serilog__MinimumLevel__Override__McpStore.Api.Mcp.Gateway, value: Debug }
  - { name: Serilog__MinimumLevel__Override__McpStore.Infrastructure.Gateway, value: Debug }
```

The log never contains header values or tokens, only header names and statuses.

| Log line | Meaning |
|---|---|
| `Gateway <slug>: forwarding the header(s) PAT, OrganisationURL of caller …` (Debug) | hop 1 is fine: the store received the headers and forwards them |
| `Gateway <slug>: caller … did not send the declared header(s) … (received: …)` (Warning) | hop 1 is broken, or the client does not send them |
| `Gateway upstream <slug> ready (N tools)` | hop 2 is fine: the MCP server accepted the connection |
| `Gateway upstream <slug> failed to start` + an exception with `401`/`403` and the server's response body | hop 2: the server refused, usually because a header did not arrive or its value is wrong |
| `Gateway upstream <slug> failed to start` + `HttpRequestException` (connection refused, name resolution, timeout, SSL) | hop 2: the pod cannot reach the server (network policy, DNS, egress proxy, certificate) |

The admin view also shows the last error: `GET /api/admin/servers/{id}/gateway` returns `running` and `error`.

## 2. Find the failing hop

Run the same `initialize` call twice: through the ingress, then straight to the pod. `initialize` makes the gateway
connect to the MCP server with the caller's headers, so it exercises both hops.

**a. Through the ingress**

```bash
curl -sS -i -X POST "https://<store-host>/gateway/<slug>/mcp" -H "Authorization: Bearer mcps_<token>" -H "Content-Type: application/json" -H "Accept: application/json, text/event-stream" -H "PAT: <pat>" -H "OrganisationURL: https://dev.azure.com/<org>" -d '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"curl","version":"1"}}}'
```

**b. Straight to the pod, bypassing nginx**

```bash
kubectl -n <namespace> port-forward deploy/<store-api> 18080:8080
```

```bash
curl -sS -i -X POST "http://127.0.0.1:18080/gateway/<slug>/mcp" -H "Authorization: Bearer mcps_<token>" -H "Content-Type: application/json" -H "Accept: application/json, text/event-stream" -H "PAT: <pat>" -H "OrganisationURL: https://dev.azure.com/<org>" -d '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"curl","version":"1"}}}'
```

**Read the result**

| a. ingress | b. pod | Failing hop | Go to |
|---|---|---|---|
| fails | works (`200`, `serverInfo` in the body) | hop 1: nginx in front of the store | [section 3](#3-hop-1-nginx-in-front-of-the-store) |
| fails | fails the same way | hop 2: between the pod and the MCP server | [section 4](#4-hop-2-from-the-pod-to-the-mcp-server) |
| works | works | the client: VS Code config, or SSE through nginx | [section 5](#5-curl-works-vs-code-does-not) |

Typical answers:

- `200` with `"serverInfo"`: the whole chain works for that request.
- `401` with `WWW-Authenticate`: the store did not accept the store token (wrong token, or `Authorization` was
  dropped on the way: check hop 1).
- `404`: unknown slug, gateway off, or the user cannot see the server.
- `502`: the gateway could not connect to the MCP server. The log line `Gateway upstream <slug> failed to start`
  holds the reason.
- `400 Request Header Or Cookie Too Large`: nginx header buffers too small (section 3).

## 3. Hop 1: nginx in front of the store

**Header names with `_`.** nginx drops them silently by default (`Organisation_URL`, `X_PAT`). Either rename the
headers with `-`, or allow underscores in the ingress-nginx ConfigMap:

```yaml
data:
  enable-underscores-in-headers: "true"
  ignore-invalid-headers: "false"
```

**Large headers.** An Entra token plus a PAT can exceed nginx's default 8 KB per header line:

```yaml
data:
  large-client-header-buffers: "4 32k"
```

**Streamed responses (SSE).** MCP Streamable HTTP can answer with `text/event-stream`. Buffering or short timeouts
make clients hang or disconnect. On the store's Ingress:

```yaml
metadata:
  annotations:
    nginx.ingress.kubernetes.io/proxy-buffering: "off"
    nginx.ingress.kubernetes.io/proxy-request-buffering: "off"
    nginx.ingress.kubernetes.io/proxy-read-timeout: "3600"
    nginx.ingress.kubernetes.io/proxy-send-timeout: "3600"
    nginx.ingress.kubernetes.io/proxy-body-size: "10m"
```

**Rules that remove headers.** Look for these in the Ingress annotations and the ConfigMap:

```bash
kubectl -n <namespace> get ingress <store-ingress> -o yaml | grep -iE "snippet|headers|more_clear|proxy_set_header"
kubectl -n ingress-nginx get configmap ingress-nginx-controller -o yaml
```

- `configuration-snippet` or `server-snippet` with `more_clear_input_headers` or `proxy_set_header <Name> ""`;
- `custom-headers` or a global `proxy-set-headers` ConfigMap that overwrites them;
- ModSecurity / OWASP CRS (`enable-modsecurity`) or another WAF that blocks or strips unknown headers;
- an external load balancer, API Management or Application Gateway in front of nginx: test it too (repeat test **a**
  against the nginx Service directly, from inside the cluster, to rule it out).

**See what nginx receives and sends.** Temporarily raise the controller log level and look for the request:

```bash
kubectl -n ingress-nginx logs deploy/ingress-nginx-controller --since=10m | grep "/gateway/<slug>/mcp"
```

## 4. Hop 2: from the pod to the MCP server

**Is the server reachable from the pod?** Run a request from inside the store pod (the image contains `curl`):

```bash
kubectl -n <namespace> exec deploy/<store-api> -- curl -sS -i -X POST "<server-url>" -H "Content-Type: application/json" -H "Accept: application/json, text/event-stream" -H "PAT: <pat>" -H "OrganisationURL: https://dev.azure.com/<org>" -d '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"curl","version":"1"}}}'
```

- Works here but not through the gateway: the headers are lost inside the store. Check the
  [rules](gateway-client-headers.md#rules): the headers are declared on the **latest** version, and the store does
  not provide the same names itself (admin gateway headers, API-key connection).
- Fails here too: the problem is the network or the server, not the store. Continue below.

**The server sits behind the same (or another) nginx.** The headers cross nginx a second time, so section 3 applies
to that ingress too. Prefer the internal Service URL as the server's remote URL:
`http://<service>.<namespace>.svc.cluster.local:<port>/mcp`.

**Egress proxy.** Check the pod's proxy variables. A corporate proxy may block the host, strip unknown headers, or
intercept TLS with its own certificate:

```bash
kubectl -n <namespace> exec deploy/<store-api> -- env | grep -i _proxy
```

Add internal hosts to `NO_PROXY` (`.svc,.cluster.local,<internal domains>`).

**Network policies and DNS.** A `NetworkPolicy` may block egress from the store namespace:

```bash
kubectl -n <namespace> get networkpolicy
kubectl -n <namespace> exec deploy/<store-api> -- getent hosts <server-host>
```

**See exactly what reaches the other side.** Point a test server at a header echo service, then call it through the
gateway:

1. Run any HTTP echo service your platform allows in the cluster (one that logs the request headers).
2. In the store, create a test server (private) with that echo service as remote URL, the same declared headers,
   and the gateway on.
3. Repeat test **a** with that test server's slug. The `initialize` call fails (the echo service is not an MCP
   server), but the echo service's log shows which headers the gateway sent.
4. Delete the test server afterwards.

## 5. curl works, VS Code does not

- **The headers are not in the VS Code config.** Open `mcp.json` (*MCP: Open User Configuration*) and check the
  server entry has `"headers"` with the exact declared names. A server installed from the marketplace reads them
  from environment variables (`PAT` → `${PAT}`), which must be set in the environment VS Code was started from.
  Re-install from the server page's **Install** tab to get the VS Code prompts instead.
- **VS Code reuses an old value.** VS Code keeps the values it prompted for. Remove the server from `mcp.json` and
  add it again (or rename its input ids) so it prompts again, then restart the server.
- **SSE through nginx.** If `curl` gets a full answer but VS Code hangs on `Starting…` or loses the connection after a
  minute, set the buffering and timeout annotations in section 3.
- **The VS Code output.** *Output* panel → *MCP: <server>* shows the HTTP status of each request and the OAuth sign-in.

## 6. What to send when asking for help

Never include tokens, PATs or header values.

1. The HTTP status and body of tests **a** and **b** (remove the `Authorization`, `PAT` values).
2. The API log lines for those requests: `Gateway <slug>: …` and `Gateway upstream <slug> …`, with the exception
   that follows `failed to start`.
3. The declared header names on the server's latest version, and whether the gateway or connection sets any of them.
4. The ingress annotations and the ingress-nginx ConfigMap `data` (without secrets).
5. Whether the MCP server is reached through an ingress, an egress proxy, or an internal Service.
