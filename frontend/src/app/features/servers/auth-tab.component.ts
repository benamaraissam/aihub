import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { ServerDetail } from '../../core/api/models';
import { AuthService } from '../../core/auth/auth.service';
import { CodeBlockComponent } from '../../shared/components/code-block.component';
import { ConnectionTabComponent } from './connection-tab.component';

/** Store OAuth scopes advertised to MCP clients (see docs/mcp-oauth.md). */
const STORE_SCOPES = ['mcp', 'offline_access'];

/**
 * Everything about authentication for one server, in its two hops: the MCP client signing in to the store (store
 * OAuth server, users from the configured providers) and the store signing in to the server (the connection: shown,
 * configured by managers, and connected by each user when it needs their own credential). Servers the store does not
 * proxy show what the publisher declared instead.
 */
@Component({
  selector: 'app-auth-tab',
  imports: [CodeBlockComponent, ConnectionTabComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let s = server();
    <div class="space-y-6 text-sm">
      @if (s.gateway_url; as url) {
        <section class="space-y-3" aria-label="Client sign-in" data-testid="client-sign-in">
          <h3 class="section-title">1 · Your MCP client signs in to the store</h3>
          <ol class="list-decimal space-y-1.5 pl-5 text-ink-secondary">
            <li>Add the server to your client with the store URL below (Install tab).</li>
            <li>
              The client opens the store's sign-in page and you continue with
              <b class="text-ink">{{ providerNames() }}</b>. The store never sees your password.
            </li>
            <li>The client receives a store token that works for this server only. You or an administrator can revoke it at any time.</li>
          </ol>
          <dl class="grid gap-3 sm:grid-cols-2">
            <div class="rounded-lg border border-line-light p-3 sm:col-span-2">
              <dt class="section-title">Server URL (resource)</dt>
              <dd class="mt-1"><app-code-block [code]="url" /></dd>
            </div>
            <div class="rounded-lg border border-line-light p-3">
              <dt class="section-title">Authorization server</dt>
              <dd class="mt-1 break-all font-mono text-xs text-ink">{{ issuer() }}</dd>
            </div>
            <div class="rounded-lg border border-line-light p-3">
              <dt class="section-title">Scopes</dt>
              <dd class="mt-1 flex flex-wrap gap-1">
                @for (sc of scopes; track sc) {
                  <span class="badge badge-secondary font-mono">{{ sc }}</span>
                }
              </dd>
            </div>
          </dl>
          <p class="text-xs text-ink-tertiary">
            OAuth 2.1 with PKCE. Clients discover the store (RFC 9728) and register automatically. Scripts can use a personal access token
            (Dashboard → Access tokens) instead.
          </p>
        </section>

        <section class="space-y-3 border-t border-line-light pt-5" aria-label="Server sign-in" data-testid="server-sign-in">
          <h3 class="section-title">2 · The store signs in to the server</h3>
          @if (remote()) {
            @if (s.client_headers?.length) {
              <div class="rounded-lg border border-line-light p-3" data-testid="auth-client-headers">
                <p class="text-ink">
                  <b>Headers from each user's client:</b>
                  @for (h of s.client_headers; track h; let last = $last) {
                    <code class="code-inline">{{ h === 'Authorization' ? 'X-Upstream-Authorization → Authorization' : h }}</code>{{ last ? '' : ', ' }}
                  }
                </p>
                <p class="mt-1 text-xs text-ink-tertiary">
                  Users set their own values in their MCP client (see the Install tab); the gateway forwards them to the server and keeps one session per
                  user. The store never stores them. Change the list with <b>Publish new version</b>.
                </p>
              </div>
            }
            @if (signedIn()) {
              <app-connection-tab [slug]="s.slug" (saved)="connectionSaved.emit()" />
            } @else {
              <p class="text-ink-tertiary">Sign in to see how the store connects to this server.</p>
            }
          } @else {
            <p class="text-ink-tertiary">The store runs this package itself. Administrators set its environment variables (secrets stay encrypted on the store).</p>
          }
        </section>
      } @else {
        <!-- Not proxied: the client talks to the server directly, with what the publisher declared. -->
        @switch (s.auth_type) {
          @case ('none') {
            <p class="text-ink-tertiary">Clients connect to this server directly, and it does not require authentication.</p>
          }
          @case ('api_key') {
            <div class="space-y-4">
              <p class="text-ink-tertiary">Clients connect directly and pass their own key through these environment variables / headers. The store never stores them.</p>
              @if (s.latest_version; as v) {
                @if (v.env_vars.length || v.headers.length) {
                  <div class="divide-line rounded-xl border border-line-light">
                    @for (e of v.env_vars; track e.name) {
                      <div class="flex items-start justify-between gap-4 p-3">
                        <div>
                          <code class="font-mono font-semibold text-ink">{{ e.name }}</code>
                          @if (e.description) {
                            <p class="text-ink-tertiary">{{ e.description }}</p>
                          }
                        </div>
                        <div class="flex gap-1">
                          @if (e.required) {
                            <span class="badge badge-warning">required</span>
                          }
                          @if (e.secret) {
                            <span class="badge badge-destructive">secret</span>
                          }
                        </div>
                      </div>
                    }
                    @for (h of v.headers; track h.name) {
                      <div class="flex items-start justify-between gap-4 p-3">
                        <div>
                          <code class="font-mono font-semibold text-ink">{{ h.name }}</code> <span class="text-xs text-ink-tertiary">HTTP header</span>
                          @if (h.description) {
                            <p class="text-ink-tertiary">{{ h.description }}</p>
                          }
                        </div>
                        @if (h.secret) {
                          <span class="badge badge-destructive">secret</span>
                        }
                      </div>
                    }
                  </div>
                }
              }
            </div>
          }
          @default {
            <div class="space-y-4">
              <p class="text-ink-tertiary">
                Clients connect directly and sign in with the server's own OAuth authorization server (RFC 9728 discovery, Authorization Code + PKCE).
              </p>
              @if (s.oauth_metadata; as m) {
                <dl class="grid gap-3 sm:grid-cols-2">
                  <div class="rounded-lg border border-line-light p-3">
                    <dt class="section-title">Resource</dt>
                    <dd class="mt-1 break-all font-mono text-xs text-ink">{{ m.resource ?? s.latest_version?.remote_url }}</dd>
                  </div>
                  <div class="rounded-lg border border-line-light p-3">
                    <dt class="section-title">Authorization servers</dt>
                    <dd class="mt-1 space-y-1 font-mono text-xs text-ink">
                      @for (a of m.authorization_servers; track a) {
                        <div class="break-all">{{ a }}</div>
                      }
                    </dd>
                  </div>
                </dl>
              }
            </div>
          }
        }
        @if (remote() && signedIn()) {
          <!-- Not proxied yet: managers set up the store's connection here and can turn the proxy on. -->
          <section class="space-y-3 border-t border-line-light pt-5" aria-label="Server sign-in" data-testid="server-sign-in">
            <h3 class="section-title">Store connection</h3>
            <app-connection-tab [slug]="s.slug" (saved)="connectionSaved.emit()" />
          </section>
        }
      }
    </div>
  `,
})
export class AuthTabComponent {
  private readonly auth = inject(AuthService);

  readonly server = input.required<ServerDetail>();
  /** The connection was changed: the page reloads the server (its declared authentication follows the connection). */
  readonly connectionSaved = output<void>();

  protected readonly signedIn = this.auth.isAuthenticated;

  protected readonly scopes = STORE_SCOPES;

  protected readonly remote = computed(() => {
    const v = this.server().latest_version;
    return !!v && v.transport !== 'stdio';
  });

  /** `https://store/gateway/<slug>/mcp` → `https://store` (the store's public base, its OAuth issuer). */
  protected readonly issuer = computed(() => this.server().gateway_url?.replace(/\/gateway\/[^/]+\/mcp$/, '') ?? '');

  protected readonly providerNames = computed(() => {
    const names = this.auth.providers().map((p) => p.displayName);
    return names.length > 1 ? `${names.slice(0, -1).join(', ')} or ${names[names.length - 1]}` : (names[0] ?? 'your organization account');
  });
}
