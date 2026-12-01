import { ChangeDetectionStrategy, Component, computed, inject, linkedSignal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatTabsModule } from '@angular/material/tabs';
import { RouterLink } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { ServerSummary } from '../../core/api/models';
import { AuthService } from '../../core/auth/auth.service';
import { AppConfigService } from '../../core/config/app-config.service';
import { json } from '../../core/utils/format';
import { CodeBlockComponent } from '../../shared/components/code-block.component';
import { PageHeaderComponent } from '../../shared/components/page-header.component';
import { IconComponent } from '../../shared/icon/icon.component';

/** Client configuration snippets for one server behind the gateway (`/gateway/<slug>/mcp`). */
export function connectSnippets(server: Pick<ServerSummary, 'slug' | 'name' | 'gateway_url'>, apiOrigin: string) {
  const url = server.gateway_url ?? `${apiOrigin}/gateway/${server.slug}/mcp`;
  const id = server.slug;
  return {
    url,
    claudeCode: `claude mcp add --transport http ${id} ${url}\n# then inside Claude Code:\n/mcp   # pick "${id}" → Authenticate`,
    claudeDesktop: json({ mcpServers: { [id]: { command: 'npx', args: ['-y', 'mcp-remote', url] } } }),
    cursor: json({ mcpServers: { [id]: { url } } }),
    vscode: json({ servers: { [id]: { type: 'http', url } } }),
    registry: `curl "${apiOrigin}/v0/servers?search=${encodeURIComponent(id)}"\ncurl "${apiOrigin}/v0/servers/${encodeURIComponent(server.name)}/versions/latest"`,
    pat: `curl ${url} \\\n  -H "Authorization: Bearer mcps_…" \\\n  -H "Content-Type: application/json" \\\n  -H "Accept: application/json, text/event-stream" \\\n  -d '{"jsonrpc":"2.0","id":1,"method":"tools/list"}'`,
  };
}

/**
 * How to connect an MCP client: pick a server behind the store gateway, copy its configuration, sign in with the
 * organization account. Plugins come from the store's marketplace (one Git URL).
 */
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

  protected readonly apiOrigin = this.appConfig.apiOrigin;
  /** MCP clients sign in through the store's own OAuth server (docs/mcp-oauth.md): the API origin is the issuer. */
  protected readonly issuer = this.apiOrigin;
  protected readonly providerNames = computed(() => this.auth.providers().map((p) => p.displayName).join(', ') || 'your organization account');

  /** Servers the caller can see that are behind the gateway. */
  protected readonly servers = rxResource({ stream: () => this.api.listServers({ gateway: true, sort: 'name', page_size: 100 }) });
  protected readonly gatewayServers = computed(() => (this.servers.hasValue() ? this.servers.value().items : []));
  /** The chosen server: the first one until the user picks another. */
  protected readonly selectedSlug = linkedSignal(() => this.gatewayServers()[0]?.slug ?? '');
  protected readonly selected = computed(() => this.gatewayServers().find((s) => s.slug === this.selectedSlug()) ?? null);
  protected readonly snippets = computed(() => {
    const server = this.selected();
    return server ? connectSnippets(server, this.apiOrigin) : null;
  });

  protected readonly marketplace = rxResource({ stream: () => this.api.marketplaceInfo() });
  protected readonly marketplaceUrl = computed(() => (this.marketplace.hasValue() ? this.marketplace.value().git_http_url : `${this.apiOrigin}/marketplace.git`));
  protected readonly marketplaceSnippets = computed(() => {
    const url = this.marketplaceUrl();
    const setting = (this.marketplace.hasValue() ? this.marketplace.value().vscode?.setting : null) ?? 'chat.plugins.marketplaces';
    return {
      vscode: json({ 'chat.plugins.enabled': true, [setting]: [url] }),
      claudeCode: `/plugin marketplace add ${url}`,
      gallery: json({ 'chat.mcp.gallery.serviceUrl': `${this.apiOrigin}/vscode` }),
    };
  });

  protected select(slug: string): void {
    this.selectedSlug.set(slug);
  }
}
