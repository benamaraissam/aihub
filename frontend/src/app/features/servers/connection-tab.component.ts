import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { ApiService } from '../../core/api/api.service';
import { Connection, ConnectionDiscovery, ConnectionInput, ConnectionMode, ConnectionTest } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { IconComponent } from '../../shared/icon/icon.component';

interface ConnectionForm {
  mode: ConnectionMode;
  header_name: string;
  header_prefix: string;
  per_user: boolean;
  api_key: string;
  authorization_endpoint: string;
  token_endpoint: string;
  client_id: string;
  client_secret: string;
  scopes: string;
  resource: string;
  proxy_enabled: boolean;
}

const MODES: { value: ConnectionMode; label: string; hint: string }[] = [
  { value: 'none', label: 'Open', hint: 'The server needs no credentials.' },
  { value: 'api_key', label: 'API key', hint: 'A key sent in an HTTP header: shared by the store, or entered by each user.' },
  { value: 'oauth_client_credentials', label: 'OAuth – service account', hint: 'The store signs in with its own client id and secret (client credentials).' },
  { value: 'oauth_user', label: 'OAuth – each user', hint: 'Every user connects their own account (authorization code + PKCE).' },
];

/**
 * Connection of the store to a remote (Streamable HTTP / SSE) MCP server. Managers configure how it is protected;
 * every user who can see the server connects their own credential when one is needed.
 */
@Component({
  selector: 'app-connection-tab',
  imports: [FormsModule, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (connection.error(); as error) {
      <div class="alert alert-error"><span>{{ error.message }}</span></div>
    } @else if (connection.value(); as c) {
      <div class="space-y-6 text-sm">
        @if (!c.is_remote) {
          <div class="alert alert-info">
            <app-icon name="info" [size]="18" class="mt-0.5" />
            <span>Connections apply to remote servers (Streamable HTTP or SSE). Hosted stdio servers are configured by admins.</span>
          </div>
        } @else {
          <!-- the caller's own credential -->
          @if (c.credential.required) {
            <section class="card space-y-3 p-4" aria-label="Your connection" data-testid="user-connection">
              <div class="flex items-center gap-2">
                <h3 class="section-title">Your connection</h3>
                @if (c.credential.connected) {
                  <span class="badge badge-success" data-testid="connected-badge"><app-icon name="check" [size]="12" /> Connected</span>
                } @else {
                  <span class="badge badge-warning">Not connected</span>
                }
              </div>
              @if (c.mode === 'oauth_user') {
                <p class="text-ink-tertiary">This server uses your own account. The store keeps your tokens encrypted and renews them for you.</p>
                <div class="flex flex-wrap gap-2">
                  <button type="button" class="btn btn-gradient btn-sm" [disabled]="busy()" (click)="connectAccount()" data-testid="connect-account">
                    <app-icon name="log-in" [size]="14" /> {{ c.credential.connected ? 'Reconnect' : 'Connect my account' }}
                  </button>
                  @if (c.credential.connected) {
                    <button type="button" class="btn btn-outline btn-sm" [disabled]="busy()" (click)="disconnect()">Disconnect</button>
                  }
                </div>
              } @else {
                <p class="text-ink-tertiary">This server needs your personal API key ({{ c.header_name }} header). It is stored encrypted and only sent to the server.</p>
                <div class="flex flex-col gap-2 sm:flex-row">
                  <label class="sr-only" for="personal-key">Your API key</label>
                  <input id="personal-key" type="password" class="input-field h-9 flex-1" autocomplete="off" data-testid="personal-key"
                    [placeholder]="c.credential.connected ? '•••••••• saved — enter a new key to replace it' : 'Your API key'"
                    [ngModel]="personalKey()" (ngModelChange)="personalKey.set($event)" />
                  <button type="button" class="btn btn-gradient btn-sm" [disabled]="busy() || !personalKey().trim()" (click)="savePersonalKey()">Save key</button>
                  @if (c.credential.connected) {
                    <button type="button" class="btn btn-outline btn-sm" [disabled]="busy()" (click)="disconnect()">Remove</button>
                  }
                </div>
              }
            </section>
          }

          <div class="flex flex-wrap items-center gap-2">
            <button type="button" class="btn btn-outline btn-sm" [disabled]="busy()" (click)="test()" data-testid="test-connection">
              <app-icon name="plug" [size]="14" /> Test connection
            </button>
            @if (testResult(); as t) {
              @if (t.ok) {
                <span class="text-success-600" data-testid="test-ok"><app-icon name="check" [size]="14" /> {{ t.server_name || 'Server' }} answered · {{ t.tools.length }} tools</span>
              } @else {
                <span class="text-danger-600" data-testid="test-error">{{ t.error }}</span>
              }
            }
          </div>

          <!-- configuration (owner, managers, admins) -->
          @if (c.can_configure) {
            <section class="space-y-4 border-t border-line-light pt-5" aria-label="Connection settings">
              <div>
                <h3 class="section-title">Connection settings</h3>
                <p class="field-hint">{{ c.remote_url }}</p>
              </div>
              <div class="grid gap-2 sm:grid-cols-2" role="radiogroup" aria-label="Authentication mode">
                @for (m of modes; track m.value) {
                  <label class="card flex cursor-pointer gap-3 p-3" [class.ring-2]="form().mode === m.value" [class.ring-primary-500]="form().mode === m.value">
                    <input type="radio" name="connection-mode" class="mt-1" [value]="m.value" [checked]="form().mode === m.value" (change)="patch('mode', m.value)" [attr.data-testid]="'mode-' + m.value" />
                    <span>
                      <span class="block font-medium text-ink">{{ m.label }}</span>
                      <span class="block text-xs text-ink-tertiary">{{ m.hint }}</span>
                    </span>
                  </label>
                }
              </div>

              @switch (form().mode) {
                @case ('api_key') {
                  <div class="grid gap-3 sm:grid-cols-2">
                    <div>
                      <label class="field-label" for="header-name">Header</label>
                      <input id="header-name" class="input-field" [ngModel]="form().header_name" (ngModelChange)="patchHeader($event)" placeholder="Authorization" />
                    </div>
                    <div>
                      <label class="field-label" for="header-prefix">Prefix</label>
                      <input id="header-prefix" class="input-field" [ngModel]="form().header_prefix" (ngModelChange)="patch('header_prefix', $event)" placeholder="Bearer " />
                      <p class="field-hint">Sent before the key, e.g. "Bearer ". Leave empty for X-API-Key style headers.</p>
                    </div>
                  </div>
                  <label class="flex items-center gap-2">
                    <input type="checkbox" [ngModel]="form().per_user" (ngModelChange)="patch('per_user', $event)" data-testid="per-user" />
                    Each user enters their own key
                  </label>
                  @if (!form().per_user) {
                    <div>
                      <label class="field-label" for="shared-key">Shared API key</label>
                      <input id="shared-key" type="password" class="input-field" autocomplete="off" data-testid="shared-key"
                        [placeholder]="c.has_api_key ? '•••••••• saved — leave empty to keep' : 'Key used by the store for every user'"
                        [ngModel]="form().api_key" (ngModelChange)="patch('api_key', $event)" />
                    </div>
                  }
                }
                @case ('oauth_client_credentials') {
                  <div class="grid gap-3 sm:grid-cols-2">
                    <div class="sm:col-span-2">
                      <label class="field-label" for="token-endpoint">Token endpoint</label>
                      <input id="token-endpoint" class="input-field" [ngModel]="form().token_endpoint" (ngModelChange)="patch('token_endpoint', $event)" placeholder="https://login.example.com/oauth2/token" />
                    </div>
                    <div>
                      <label class="field-label" for="client-id">Client id</label>
                      <input id="client-id" class="input-field" [ngModel]="form().client_id" (ngModelChange)="patch('client_id', $event)" />
                    </div>
                    <div>
                      <label class="field-label" for="client-secret">Client secret</label>
                      <input id="client-secret" type="password" class="input-field" autocomplete="off"
                        [placeholder]="c.has_client_secret ? '•••••••• saved — leave empty to keep' : ''"
                        [ngModel]="form().client_secret" (ngModelChange)="patch('client_secret', $event)" />
                    </div>
                    <div>
                      <label class="field-label" for="scopes">Scopes</label>
                      <input id="scopes" class="input-field" [ngModel]="form().scopes" (ngModelChange)="patch('scopes', $event)" placeholder="api://my-mcp/.default" />
                    </div>
                    <div>
                      <label class="field-label" for="resource">Resource (optional)</label>
                      <input id="resource" class="input-field" [ngModel]="form().resource" (ngModelChange)="patch('resource', $event)" />
                    </div>
                  </div>
                }
                @case ('oauth_user') {
                  <div class="flex flex-wrap items-center gap-2">
                    <button type="button" class="btn btn-outline btn-sm" [disabled]="busy()" (click)="discover(false)" data-testid="discover">
                      <app-icon name="search" [size]="14" /> Detect from the server
                    </button>
                    @if (discovery()?.registration_endpoint) {
                      <button type="button" class="btn btn-outline btn-sm" [disabled]="busy()" (click)="discover(true)">
                        <app-icon name="sparkles" [size]="14" /> Register a client automatically
                      </button>
                    }
                    @if (discovery()?.message; as message) {
                      <span class="text-xs text-ink-tertiary">{{ message }}</span>
                    }
                  </div>
                  <div class="grid gap-3 sm:grid-cols-2">
                    <div>
                      <label class="field-label" for="authorization-endpoint">Authorization endpoint</label>
                      <input id="authorization-endpoint" class="input-field" [ngModel]="form().authorization_endpoint" (ngModelChange)="patch('authorization_endpoint', $event)" />
                    </div>
                    <div>
                      <label class="field-label" for="user-token-endpoint">Token endpoint</label>
                      <input id="user-token-endpoint" class="input-field" [ngModel]="form().token_endpoint" (ngModelChange)="patch('token_endpoint', $event)" />
                    </div>
                    <div>
                      <label class="field-label" for="user-client-id">Client id</label>
                      <input id="user-client-id" class="input-field" [ngModel]="form().client_id" (ngModelChange)="patch('client_id', $event)" />
                    </div>
                    <div>
                      <label class="field-label" for="user-client-secret">Client secret (confidential clients)</label>
                      <input id="user-client-secret" type="password" class="input-field" autocomplete="off"
                        [placeholder]="c.has_client_secret ? '•••••••• saved — leave empty to keep' : 'Leave empty for a public client'"
                        [ngModel]="form().client_secret" (ngModelChange)="patch('client_secret', $event)" />
                    </div>
                    <div class="sm:col-span-2">
                      <label class="field-label" for="user-scopes">Scopes</label>
                      <input id="user-scopes" class="input-field" [ngModel]="form().scopes" (ngModelChange)="patch('scopes', $event)" placeholder="api://my-mcp/access_as_user offline_access" />
                    </div>
                    <div class="sm:col-span-2">
                      <label class="field-label" for="user-resource">Resource (optional)</label>
                      <input id="user-resource" class="input-field" [ngModel]="form().resource" (ngModelChange)="patch('resource', $event)" placeholder="Defaults to the server URL" data-testid="user-resource" />
                      <p class="field-hint">Sent as the RFC 8707 <code class="font-mono">resource</code>. Leave empty for Microsoft Entra ID: the audience comes from the scopes.</p>
                    </div>
                  </div>
                  <p class="field-hint">Redirect URI to register at the authorization server: <code class="font-mono">{{ redirectUri }}</code></p>
                }
              }

              <label class="flex items-start gap-2">
                <input type="checkbox" class="mt-1" [ngModel]="form().proxy_enabled" (ngModelChange)="patch('proxy_enabled', $event)" data-testid="proxy-enabled" />
                <span>
                  <span class="block text-ink">Expose through the store proxy</span>
                  <span class="block text-xs text-ink-tertiary">Users connect to the store with their store account; the store adds the credentials above and never reveals them.</span>
                </span>
              </label>

              <div class="flex gap-2">
                <button type="button" class="btn btn-gradient btn-sm" [disabled]="busy() || !dirty()" (click)="save()" data-testid="save-connection">Save</button>
                <button type="button" class="btn btn-ghost btn-sm" [disabled]="busy() || !dirty()" (click)="reset(c)">Cancel</button>
              </div>
            </section>
          }
        }
      </div>
    } @else {
      <div class="skeleton h-40" aria-busy="true"></div>
    }
  `,
})
export class ConnectionTabComponent {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);

  readonly slug = input.required<string>();
  /** The connection was saved: the server's declared authentication follows it. */
  readonly saved = output<void>();

  protected readonly modes = MODES;
  protected readonly redirectUri = `${window.location.origin}/connections/callback`;
  protected readonly busy = signal(false);
  protected readonly personalKey = signal('');
  protected readonly testResult = signal<ConnectionTest | null>(null);
  protected readonly discovery = signal<ConnectionDiscovery | null>(null);
  protected readonly form = signal<ConnectionForm>(toForm(null));

  protected readonly connection = rxResource({
    params: () => this.slug(),
    stream: ({ params }) => this.api.connection(params),
  });

  protected readonly dirty = computed(() => {
    const c = this.connection.value();
    return !!c && JSON.stringify(toForm(c)) !== JSON.stringify(this.form());
  });

  constructor() {
    effect(() => {
      const c = this.connection.value();
      if (c) this.form.set(toForm(c));
    });
  }

  protected patch<K extends keyof ConnectionForm>(key: K, value: ConnectionForm[K]): void {
    this.form.update((f) => ({ ...f, [key]: value }));
  }

  /** "Authorization" defaults to a "Bearer " prefix; other headers (X-API-Key…) to none. */
  protected patchHeader(name: string): void {
    this.form.update((f) => {
      const wasAuthorization = f.header_name.trim().toLowerCase() === 'authorization';
      const isAuthorization = name.trim().toLowerCase() === 'authorization';
      const prefix = wasAuthorization && !isAuthorization && f.header_prefix === 'Bearer ' ? '' : !wasAuthorization && isAuthorization && !f.header_prefix ? 'Bearer ' : f.header_prefix;
      return { ...f, header_name: name, header_prefix: prefix };
    });
  }

  protected reset(c: Connection): void {
    this.form.set(toForm(c));
  }

  protected save(): void {
    const f = this.form();
    const body: ConnectionInput = {
      mode: f.mode,
      header_name: f.header_name,
      header_prefix: f.header_prefix,
      per_user: f.per_user,
      api_key: f.api_key || null,
      authorization_endpoint: f.authorization_endpoint,
      token_endpoint: f.token_endpoint,
      client_id: f.client_id,
      client_secret: f.client_secret || null,
      scopes: f.scopes,
      resource: f.resource,
      proxy_enabled: f.proxy_enabled,
    };
    this.run(this.api.updateConnection(this.slug(), body), (c) => {
      this.connection.set(c);
      this.testResult.set(null);
      this.notify.success('Connection saved');
      this.saved.emit();
    });
  }

  protected test(): void {
    this.testResult.set(null);
    this.run(this.api.testConnection(this.slug()), (t) => this.testResult.set(t));
  }

  protected discover(register: boolean): void {
    this.run(this.api.discoverConnection(this.slug(), register), (d) => {
      this.discovery.set(d);
      this.form.update((f) => ({
        ...f,
        authorization_endpoint: d.authorization_endpoint ?? f.authorization_endpoint,
        token_endpoint: d.token_endpoint ?? f.token_endpoint,
        scopes: f.scopes || d.scopes_supported.join(' '),
        resource: d.resource ?? f.resource,
      }));
      if (register) {
        this.notify.success(`Client ${d.registered_client_id} registered`);
        this.connection.reload();
        this.saved.emit();
      }
    });
  }

  protected savePersonalKey(): void {
    this.run(this.api.setConnectionKey(this.slug(), this.personalKey().trim()), (c) => {
      this.personalKey.set('');
      this.connection.set(c);
      this.notify.success('Your key is saved');
    });
  }

  protected disconnect(): void {
    this.run(this.api.disconnect(this.slug()), (c) => {
      this.connection.set(c);
      this.testResult.set(null);
    });
  }

  protected connectAccount(): void {
    this.run(this.api.connectionAuthorizeUrl(this.slug(), `/servers/${this.slug()}?tab=auth`), (r) => window.location.assign(r.authorization_url));
  }

  private run<T>(request: Observable<T>, next: (value: T) => void): void {
    this.busy.set(true);
    request.subscribe({
      next: (value) => {
        this.busy.set(false);
        next(value);
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.notify.error(e instanceof Error ? e.message : 'Request failed');
      },
    });
  }
}

function toForm(c: Connection | null): ConnectionForm {
  return {
    mode: c?.mode ?? 'none',
    header_name: c?.header_name ?? 'Authorization',
    header_prefix: c?.header_prefix ?? 'Bearer ',
    per_user: c?.per_user ?? false,
    api_key: '',
    authorization_endpoint: c?.authorization_endpoint ?? '',
    token_endpoint: c?.token_endpoint ?? '',
    client_id: c?.client_id ?? '',
    client_secret: '',
    scopes: c?.scopes ?? '',
    resource: c?.resource ?? '',
    proxy_enabled: c?.proxy_enabled ?? false,
  };
}
