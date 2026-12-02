import { ServerSummary } from '../api/models';
import { json } from './format';

/** Client configuration snippets for one server behind the gateway (`/gateway/<slug>/mcp`). */
export function connectSnippets(server: Pick<ServerSummary, 'slug' | 'name' | 'gateway_url'>, apiOrigin: string) {
  const url = server.gateway_url ?? `${apiOrigin}/gateway/${server.slug}/mcp`;
  const id = server.slug;
  return {
    store: false,
    url,
    claudeCode: `claude mcp add --transport http ${id} ${url}\n# then inside Claude Code:\n/mcp   # pick "${id}" → Authenticate`,
    claudeDesktop: json({ mcpServers: { [id]: { command: 'npx', args: ['-y', 'mcp-remote', url] } } }),
    cursor: json({ mcpServers: { [id]: { url } } }),
    vscode: json({ servers: { [id]: { type: 'http', url } } }),
    registry: `curl "${apiOrigin}/v0/servers?search=${encodeURIComponent(id)}"\ncurl "${apiOrigin}/v0/servers/${encodeURIComponent(server.name)}/versions/latest"`,
    pat: `curl ${url} \\\n  -H "Authorization: Bearer mcps_…" \\\n  -H "Content-Type: application/json" \\\n  -H "Accept: application/json, text/event-stream" \\\n  -d '{"jsonrpc":"2.0","id":1,"method":"tools/list"}'`,
  };
}

/** Body of the example script call (single quotes keep it intact in bash and PowerShell). */
const SEARCH_SKILLS = '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"search_skills","arguments":{"query":"pdf"}}}';

/**
 * Snippets for the store's own endpoint (Agent Skills and catalogue search): `/mcp` lists every skill the user can see,
 * `/mcp/saved` only the ones they saved.
 */
export function storeSnippets(apiOrigin: string, id = 'mcp-store', savedOnly = false) {
  const url = `${apiOrigin}/mcp${savedOnly ? '/saved' : ''}`;
  return {
    ...connectSnippets({ slug: id, name: id, gateway_url: url }, apiOrigin),
    store: true,
    registry: `curl "${apiOrigin}/v0/servers?search=postgres"`,
    pat: `curl ${url} \\\n  -H "Authorization: Bearer mcps_…" \\\n  -H "Content-Type: application/json" \\\n  -H "Accept: application/json, text/event-stream" \\\n  -d '${SEARCH_SKILLS}'`,
    patPowerShell:
      `$body = '${SEARCH_SKILLS}'\n` +
      `Invoke-RestMethod "${url}" -Method Post -ContentType "application/json" -Body $body \`\n` +
      `  -Headers @{ Authorization = "Bearer mcps_…"; Accept = "application/json, text/event-stream" }`,
  };
}
