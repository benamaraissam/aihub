import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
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
import { ShellSnippetComponent } from '../../shared/components/shell-snippet.component';
import { IconComponent } from '../../shared/icon/icon.component';

export { connectSnippets, storeSnippets };

/** VS Code setting that loads Agent Skills from MCP servers (Skills extension, VS Code 1.147+, off by default). */
export const VSCODE_MCP_SKILLS_SETTING = 'chat.agentHost.mcpSkills.enabled';

/**
 * How to connect an MCP client to the store, once for the whole store: its skills endpoint (`/mcp`), the gateway URL
 * pattern of its servers (`/gateway/<slug>/mcp`, each server's Install tab has its ready-made configuration), the plugin
 * marketplace and the registry API. Everything signs in with the organization account.
 */
@Component({
  selector: 'app-connect-page',
  imports: [RouterLink, MatTabsModule, PageHeaderComponent, CodeBlockComponent, ShellSnippetComponent, IconComponent],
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
  protected readonly skillsSetting = VSCODE_MCP_SKILLS_SETTING;

  protected readonly marketplace = rxResource({ stream: () => this.api.marketplaceInfo() });
  protected readonly storeIdLabel = computed(() => (this.marketplace.hasValue() ? this.marketplace.value().name : 'mcp-store'));

  /** The store endpoint: Agent Skills and catalogue search. */
  /** Which skills the endpoint lists: every skill the user can see, or only the ones they saved. */
  protected readonly savedOnly = signal(false);
  protected readonly store = computed(() => storeSnippets(this.apiOrigin, this.storeIdLabel(), this.savedOnly()));
  /** A server behind the gateway: same configuration, its own URL. */
  protected readonly gatewayPattern = `${this.apiOrigin}/gateway/<server>/mcp`;
  protected readonly gatewayExample = computed(() => json({ servers: { '<server>': { type: 'http', url: this.gatewayPattern } } }));
  protected readonly vscodeSkills = json({ [VSCODE_MCP_SKILLS_SETTING]: true });

  protected readonly marketplaceUrl = computed(() => (this.marketplace.hasValue() ? this.marketplace.value().git_http_url : `${this.apiOrigin}/marketplace.git`));
  protected readonly marketplaceSnippets = computed(() => {
    const url = this.marketplaceUrl();
    const setting = (this.marketplace.hasValue() ? this.marketplace.value().vscode?.setting : null) ?? 'chat.plugins.marketplaces';
    return {
      vscode: json({ 'chat.plugins.enabled': true, [setting]: [url] }),
      claudeCode: `/plugin marketplace add ${url}`,
    };
  });
  protected readonly registry = computed(() => ({
    gallery: json({ 'chat.mcp.gallery.enabled': true, 'chat.mcp.gallery.serviceUrl': `${this.apiOrigin}/vscode` }),
    /** VS Code fetches the gallery from its window, whose CSP only allows https. */
    galleryNeedsHttps: this.apiOrigin.startsWith('http:'),
    local: /^http:\/\/(127\.0\.0\.1|localhost)(:|\/|$)/.test(this.apiOrigin),
    curl: `curl "${this.apiOrigin}/v0/servers?search=postgres"`,
  }));
}
