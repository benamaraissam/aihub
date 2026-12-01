import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { ApiService } from '../../core/api/api.service';
import { OAuthClient, OAuthClientCreated, OAuthClientKind, OAuthClientStatus } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { ShortDatePipe, TimeAgoPipe } from '../../core/utils/format.pipes';
import { CodeBlockComponent } from '../../shared/components/code-block.component';
import { CopyButtonComponent } from '../../shared/components/copy-button.component';
import { EmptyStateComponent } from '../../shared/components/empty-state.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { IconComponent } from '../../shared/icon/icon.component';

const KIND_LABELS: Record<OAuthClientKind, string> = {
  dynamic: 'Self-registered',
  metadata_document: 'Metadata document',
  manual: 'Created by an admin',
};

/** Splits the redirect URI textarea: one URI per line (or separated by spaces / commas). */
export function parseRedirectUris(text: string): string[] {
  return [...new Set(text.split(/[\s,]+/).map((u) => u.trim()).filter(Boolean))];
}

/**
 * Admin: the applications (VS Code, Claude, Cursor, scripts…) that sign users in through the store's OAuth
 * authorization server. Users themselves stay in Entra ID / Duende; this panel only governs the apps.
 */
@Component({
  selector: 'app-oauth-clients-panel',
  imports: [FormsModule, IconComponent, ErrorAlertComponent, EmptyStateComponent, CodeBlockComponent, CopyButtonComponent, ShortDatePipe, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="grid gap-4 xl:grid-cols-[minmax(0,1fr)_340px]">
      <section aria-labelledby="oauth-clients-heading" class="min-w-0 space-y-3">
        <div class="flex flex-wrap items-center gap-3">
          <h2 id="oauth-clients-heading" class="text-base font-semibold text-ink">Applications</h2>
          @if (pendingCount()) {
            <span class="badge badge-warning" data-testid="pending-count">{{ pendingCount() }} awaiting approval</span>
          }
          <p class="w-full text-sm text-ink-tertiary">
            MCP clients register here on their own (loopback, native and trusted HTTPS redirects are approved automatically).
            Users still sign in with your identity provider: blocking an app or signing everyone out takes effect immediately.
          </p>
        </div>

        @if (clients.error()) {
          <app-error-alert heading="Could not load applications" [error]="clients.error()" [retryable]="true" (retry)="clients.reload()" />
        } @else if (clients.hasValue()) {
          <ul class="space-y-3" aria-label="Applications" [attr.aria-busy]="clients.isLoading()">
            @for (c of clients.value(); track c.id) {
              <li class="card p-4" [attr.data-testid]="'oauth-client-' + c.client_id">
                <div class="flex flex-col gap-3 md:flex-row md:items-start md:justify-between">
                  <div class="min-w-0 flex-1">
                    <div class="flex flex-wrap items-center gap-2">
                      <span class="font-medium text-ink">{{ c.name }}</span>
                      <span class="badge" [class]="statusClass(c.status)">{{ c.status }}</span>
                      <span class="badge badge-outline">{{ kindLabel(c.kind) }}</span>
                      @if (c.confidential) {
                        <span class="badge badge-secondary"><app-icon name="key-round" [size]="12" /> confidential</span>
                      }
                    </div>
                    <div class="mt-1 flex items-center gap-1 font-mono text-xs text-ink-tertiary">
                      <span class="truncate">{{ c.client_id }}</span>
                      <app-copy-button [text]="c.client_id" label="Copy client id" />
                    </div>
                    <ul class="mt-2 space-y-0.5 text-xs text-ink-secondary" aria-label="Redirect URIs">
                      @for (u of c.redirect_uris; track u) {
                        <li class="break-all font-mono">{{ u }}</li>
                      }
                    </ul>
                    <p class="mt-2 text-xs text-ink-tertiary">
                      {{ c.active_grants }} signed-in {{ c.active_grants === 1 ? 'user' : 'users' }} · added {{ c.created_at | shortDate }}
                      · {{ c.last_used_at ? 'last used ' + (c.last_used_at | timeAgo) : 'never used' }}
                      @if (c.software_id) {
                        · {{ c.software_id }} {{ c.software_version }}
                      }
                    </p>
                  </div>
                  <div class="flex flex-wrap gap-2 md:w-56 md:flex-col">
                    @switch (c.status) {
                      @case ('pending') {
                        <button type="button" class="btn btn-primary btn-sm" [disabled]="busy() === c.id" (click)="setStatus(c, 'active')" data-testid="approve"><app-icon name="check" [size]="14" /> Approve</button>
                        <button type="button" class="btn btn-secondary btn-sm" [disabled]="busy() === c.id" (click)="setStatus(c, 'blocked')"><app-icon name="shield-alert" [size]="14" /> Block</button>
                      }
                      @case ('active') {
                        <button type="button" class="btn btn-secondary btn-sm" [disabled]="busy() === c.id" (click)="setStatus(c, 'blocked')" data-testid="block"><app-icon name="shield-alert" [size]="14" /> Block</button>
                      }
                      @case ('blocked') {
                        <button type="button" class="btn btn-secondary btn-sm" [disabled]="busy() === c.id" (click)="setStatus(c, 'active')" data-testid="unblock"><app-icon name="refresh-cw" [size]="14" /> Unblock</button>
                      }
                    }
                    <button type="button" class="btn btn-secondary btn-sm" [disabled]="busy() === c.id || !c.active_grants" (click)="revoke(c)"><app-icon name="log-out" [size]="14" /> Sign everyone out</button>
                    <button type="button" class="btn btn-danger btn-sm" [disabled]="busy() === c.id" (click)="remove(c)"><app-icon name="trash-2" [size]="14" /> Delete</button>
                  </div>
                </div>
              </li>
            } @empty {
              <app-empty-state icon="key-round" title="No applications yet" description="They appear when an MCP client (VS Code, Claude, Cursor…) connects to a store MCP endpoint for the first time." />
            }
          </ul>
        } @else {
          <div class="skeleton h-48" aria-busy="true"></div>
        }
      </section>

      <aside class="space-y-3">
        <form class="card space-y-3 p-4" (ngSubmit)="create()" aria-labelledby="new-client-heading">
          <h3 id="new-client-heading" class="text-sm font-semibold text-ink">Add an application</h3>
          <p class="text-xs text-ink-tertiary">For clients that cannot register themselves, or server-side apps that need a secret.</p>
          <div>
            <label class="field-label" for="client-name">Name</label>
            <input id="client-name" name="name" class="input-field h-9" maxlength="100" placeholder="Ops automation" [ngModel]="name()" (ngModelChange)="name.set($event)" data-testid="client-name" />
          </div>
          <div>
            <label class="field-label" for="client-redirects">Redirect URIs</label>
            <textarea id="client-redirects" name="redirects" rows="3" class="input-field font-mono text-xs" placeholder="https://app.example.com/oauth/callback" [ngModel]="redirects()" (ngModelChange)="redirects.set($event)" data-testid="client-redirects"></textarea>
            <p class="mt-1 text-xs text-ink-tertiary">One per line: https, http://127.0.0.1 (any port) or a custom scheme.</p>
          </div>
          <label class="flex items-start gap-2 text-sm text-ink-secondary">
            <input type="checkbox" name="confidential" class="mt-1" [ngModel]="confidential()" (ngModelChange)="confidential.set($event)" />
            <span>Confidential client <span class="block text-xs text-ink-tertiary">Issue a client secret (the app keeps it on a server).</span></span>
          </label>
          <button type="submit" class="btn btn-primary btn-sm w-full" [disabled]="!canCreate() || creating()" data-testid="create-client"><app-icon name="plus" [size]="14" /> Create application</button>
        </form>

        @if (created(); as c) {
          <div class="card space-y-2 p-4" role="status" data-testid="client-created">
            <h3 class="text-sm font-semibold text-ink">“{{ c.client.name }}” created</h3>
            <p class="text-xs text-ink-tertiary">Client id</p>
            <app-code-block [code]="c.client.client_id" />
            @if (c.client_secret) {
              <p class="text-xs font-medium text-ink-secondary">Client secret — copy it now, it will not be shown again.</p>
              <app-code-block [code]="c.client_secret" />
            }
            <button type="button" class="btn btn-ghost btn-sm" (click)="created.set(null)">Done</button>
          </div>
        }
      </aside>
    </div>
  `,
})
export class OAuthClientsPanelComponent {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);

  protected readonly clients = rxResource({ stream: () => this.api.oauthClients() });
  protected readonly busy = signal<string | null>(null);
  protected readonly name = signal('');
  protected readonly redirects = signal('');
  protected readonly confidential = signal(false);
  protected readonly creating = signal(false);
  protected readonly created = signal<OAuthClientCreated | null>(null);

  protected readonly pendingCount = computed(() => (this.clients.value() ?? []).filter((c) => c.status === 'pending').length);
  protected readonly canCreate = computed(() => !!this.name().trim() && parseRedirectUris(this.redirects()).length > 0);

  protected kindLabel(kind: OAuthClientKind): string {
    return KIND_LABELS[kind];
  }

  protected statusClass(status: OAuthClientStatus): string {
    return status === 'active' ? 'badge-success' : status === 'pending' ? 'badge-warning' : 'badge-destructive';
  }

  protected setStatus(client: OAuthClient, status: OAuthClientStatus): void {
    const verb = status === 'active' ? (client.status === 'pending' ? 'approved' : 'unblocked') : 'blocked';
    this.run(client, this.api.setOAuthClientStatus(client.id, status), `“${client.name}” ${verb}`);
  }

  protected revoke(client: OAuthClient): void {
    if (!window.confirm(`Sign every user out of “${client.name}”? They will have to sign in again from the app.`)) return;
    this.run(client, this.api.revokeOAuthClient(client.id), `Signed everyone out of “${client.name}”`);
  }

  protected remove(client: OAuthClient): void {
    if (!window.confirm(`Delete “${client.name}”? Its users are signed out; a self-registering app can register again.`)) return;
    this.run(client, this.api.deleteOAuthClient(client.id), `“${client.name}” deleted`);
  }

  protected create(): void {
    if (!this.canCreate()) return;
    this.creating.set(true);
    this.api.createOAuthClient({ name: this.name().trim(), redirect_uris: parseRedirectUris(this.redirects()), confidential: this.confidential() }).subscribe({
      next: (created) => {
        this.creating.set(false);
        this.created.set(created);
        this.name.set('');
        this.redirects.set('');
        this.confidential.set(false);
        this.clients.reload();
      },
      error: (e: unknown) => {
        this.creating.set(false);
        this.notify.error(e instanceof Error ? e.message : 'Could not create the application');
      },
    });
  }

  private run(client: OAuthClient, request: Observable<unknown>, success: string): void {
    this.busy.set(client.id);
    request.subscribe({
      next: () => {
        this.busy.set(null);
        this.notify.success(success);
        this.clients.reload();
      },
      error: (e: unknown) => {
        this.busy.set(null);
        this.notify.error(e instanceof Error ? e.message : 'Action failed');
      },
    });
  }
}
