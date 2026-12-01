import { ChangeDetectionStrategy, Component, computed, inject, linkedSignal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatTabsModule } from '@angular/material/tabs';
import { RouterLink } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { AuthService } from '../../core/auth/auth.service';
import { AppConfigService } from '../../core/config/app-config.service';
import { json } from '../../core/utils/format';
import { connectSnippets, storeSnippets } from '../../core/utils/mcp-snippets';
import { CodeBlockComponent } from '../../shared/components/code-block.component';
import { PageHeaderComponent } from '../../shared/components/page-header.component';
import { IconComponent } from '../../shared/icon/icon.component';

export { connectSnippets, storeSnippets };

/** Picker value of the store's own MCP endpoint (`/mcp`: skills and catalogue search). */
export const STORE_ENDPOINT = '__store__';

/** What the store endpoint offers (Skills extension SEP-2640 and convenience tools). */
export const STORE_METHODS: readonly (readonly [string, string])[] = [
  ['search_skills · get_skill · read_skill_file', 'Tools: find a skill, load its instructions and files (any MCP client)'],
  ['skills/list · skills/get · resources/read', 'Skills extension (io.modelcontextprotocol/skills): skill:// resources with digests'],
  ['search_servers · get_server', 'Tools: search the catalogue and get a server\'s configuration'],
];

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
  protected readonly storeEndpoint = STORE_ENDPOINT;
  protected readonly storeMethods = STORE_METHODS;
  /** The chosen server: the first gateway server (or the store endpoint) until the user picks another. */
  protected readonly selectedSlug = linkedSignal(() => this.gatewayServers()[0]?.slug ?? STORE_ENDPOINT);
  protected readonly selected = computed(() => this.gatewayServers().find((s) => s.slug === this.selectedSlug()) ?? null);
  protected readonly snippets = computed(() => {
    if (!this.servers.hasValue()) return null;
    const server = this.selected();
    return server ? connectSnippets(server, this.apiOrigin) : storeSnippets(this.apiOrigin, this.marketplace.hasValue() ? this.marketplace.value().name : undefined);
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
