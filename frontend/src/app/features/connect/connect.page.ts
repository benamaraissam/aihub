import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatTabsModule } from '@angular/material/tabs';
import { RouterLink } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { AuthService } from '../../core/auth/auth.service';
import { AppConfigService } from '../../core/config/app-config.service';
import { json } from '../../core/utils/format';
import { CodeBlockComponent } from '../../shared/components/code-block.component';
import { PageHeaderComponent } from '../../shared/components/page-header.component';
import { IconComponent } from '../../shared/icon/icon.component';

export const MCP_METHODS: readonly (readonly [string, string])[] = [
  ['skills/list', 'Extension method: paginated Skill entries (uri, frontmatter, resources with digests)'],
  ['skills/get', 'Extension method: one Skill entry by skill://<name>/SKILL.md URI'],
  ['resources/read', 'Base method: read skill://<name>/<file> (SKILL.md as text/markdown)'],
  ['resources/directory/read', 'Extension method (directoryRead): list a skill folder'],
  ['search_servers', 'Tool: full-text search over published MCP servers'],
  ['get_server', 'Tool: manifest (server.json), README and client configs for one server'],
  ['search_skills', 'Tool: search Agent Skills by name or description'],
  ['get_skill / read_skill_file', 'Tools: skill instructions and files for hosts without the extension'],
];

@Component({
  selector: 'app-connect-page',
  imports: [RouterLink, MatTabsModule, PageHeaderComponent, CodeBlockComponent, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './connect.page.html',
})
export class ConnectPage {
  private readonly api = inject(ApiService);
  protected readonly auth = inject(AuthService);
  private readonly appConfig = inject(AppConfigService);

  protected readonly methods = MCP_METHODS;
  protected readonly apiOrigin = this.appConfig.apiOrigin;
  protected readonly mcpUrl = `${this.apiOrigin}/mcp`;
  /** MCP clients sign in through the store's own OAuth server (docs/mcp-oauth.md): the API origin is the issuer. */
  protected readonly issuer = this.apiOrigin;
  protected readonly providerNames = computed(() => this.auth.providers().map((p) => p.displayName).join(', ') || 'your organization account');

  protected readonly marketplace = rxResource({ stream: () => this.api.marketplaceInfo() });
  protected readonly mp = computed(() => (this.marketplace.hasValue() ? this.marketplace.value() : null));

  protected readonly snippets = computed(() => {
    const url = this.mcpUrl;
    const base = this.apiOrigin;
    const mp = this.mp();
    const gitUrl = mp?.git_http_url ?? `${base}/marketplace.git`;
    const vscodeSetting = mp?.vscode?.setting ?? 'chat.plugins.marketplaces';
    return {
      claudeCode: `claude mcp add --transport http mcp-store ${url}\n# then inside Claude Code:\n/mcp   # pick "mcp-store" → Authenticate`,
      claudeDesktop: json({ mcpServers: { 'mcp-store': { command: 'npx', args: ['-y', 'mcp-remote', url] } } }),
      cursor: json({ mcpServers: { 'mcp-store': { url } } }),
      vscode: json({ servers: { 'mcp-store': { type: 'http', url } } }),
      vscodeFile: json({ 'chat.plugins.enabled': true, [vscodeSetting]: [mp?.git_file_uri ?? 'file:///path/to/data/marketplace.git'] }),
      vscodeHttp: json({ [vscodeSetting]: [gitUrl] }),
      pluginAdd: `/plugin marketplace add ${gitUrl}`,
      gitClone: `git clone ${gitUrl}`,
      gallery: json({ 'chat.mcp.gallery.serviceUrl': `${base}/vscode` }),
      registry: `curl "${base}/v0/servers?search=postgres"\ncurl "${base}/v0/servers/io.github.modelcontextprotocol/time/versions/latest"`,
      pat: `curl ${url} \\\n  -H "Authorization: Bearer mcps_…" \\\n  -H "Content-Type: application/json" \\\n  -H "Accept: application/json, text/event-stream" \\\n  -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"search_skills","arguments":{"query":"pdf"}}}'`,
    };
  });
}
