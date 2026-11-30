import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatDialog } from '@angular/material/dialog';
import { ApiService } from '../../core/api/api.service';
import { ApiToken } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { ShortDatePipe } from '../../core/utils/format.pipes';
import { EmptyStateComponent } from '../../shared/components/empty-state.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { IconComponent } from '../../shared/icon/icon.component';
import { TokenCreatedDialogComponent } from './token-created.dialog';

/** Personal access tokens (`mcps_…`) for CLI tools and MCP clients that cannot run a browser login. */
@Component({
  selector: 'app-tokens-panel',
  imports: [FormsModule, EmptyStateComponent, ErrorAlertComponent, IconComponent, ShortDatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="grid gap-6 lg:grid-cols-[minmax(0,1fr)_360px]">
      <div>
        @if (tokens.error()) {
          <app-error-alert [error]="tokens.error()" [retryable]="true" (retry)="tokens.reload()" />
        } @else if (tokens.hasValue()) {
          @if (tokens.value().length) {
            <ul class="card divide-line">
              @for (t of tokens.value(); track t.id) {
                <li class="flex items-center justify-between gap-4 p-4">
                  <div class="min-w-0">
                    <div class="font-medium text-ink">{{ t.name }}</div>
                    <div class="font-mono text-xs text-ink-tertiary">{{ t.prefix }}…</div>
                    <div class="text-xs text-ink-tertiary">
                      created {{ t.created_at | shortDate }}
                      @if (t.expires_at) {
                        · expires {{ t.expires_at | shortDate }}
                      }
                      @if (t.last_used_at) {
                        · last used {{ t.last_used_at | shortDate }}
                      }
                    </div>
                  </div>
                  <button type="button" class="btn btn-ghost btn-icon text-error-600" (click)="revoke(t)" [disabled]="revoking() === t.id" [attr.aria-label]="'Revoke ' + t.name">
                    <app-icon name="trash-2" [size]="16" />
                  </button>
                </li>
              }
            </ul>
          } @else {
            <app-empty-state icon="key-round" title="No personal access tokens" description="Create one to authenticate CLI tools or MCP clients that cannot run a browser login." />
          }
        } @else {
          <div class="skeleton h-32"></div>
        }
      </div>
      <form class="card h-fit p-5" (ngSubmit)="create()">
        <h3 class="font-medium text-ink">Create token</h3>
        <p class="mt-1 text-sm text-ink-secondary">
          Tokens inherit your permissions and can be used as <code class="code-inline">Authorization: Bearer mcps_…</code> on the REST API and the MCP endpoint.
        </p>
        <div class="mt-4 space-y-3">
          <div>
            <label class="field-label" for="tk-name">Name <span class="text-error-500">*</span></label>
            <input id="tk-name" name="name" class="input-field" placeholder="claude-code laptop" maxlength="100" [ngModel]="name()" (ngModelChange)="name.set($event)" required />
          </div>
          <div>
            <label class="field-label" for="tk-days">Expires in (days)</label>
            <input id="tk-days" name="days" type="number" min="1" max="3650" class="input-field" [ngModel]="days()" (ngModelChange)="days.set($event)" />
            <p class="field-hint">Leave empty for no expiry</p>
          </div>
          <app-error-alert [error]="error()" />
          <button type="submit" class="btn btn-primary w-full" [disabled]="!name().trim() || creating()"><app-icon name="plus" [size]="16" /> Generate</button>
        </div>
      </form>
    </div>
  `,
})
export class TokensPanelComponent {
  private readonly api = inject(ApiService);
  private readonly dialog = inject(MatDialog);
  private readonly notify = inject(NotifyService);

  protected readonly tokens = rxResource({ stream: () => this.api.listTokens() });
  protected readonly name = signal('');
  protected readonly days = signal<number | string | null>(90);
  protected readonly creating = signal(false);
  protected readonly revoking = signal<string | null>(null);
  protected readonly error = signal<unknown>(null);

  create(): void {
    const days = this.days();
    const expires = days === null || days === '' ? null : Number(days);
    this.creating.set(true);
    this.error.set(null);
    this.api.createToken({ name: this.name().trim(), expires_in_days: expires }).subscribe({
      next: (t) => {
        this.creating.set(false);
        this.name.set('');
        this.tokens.reload();
        this.dialog.open(TokenCreatedDialogComponent, { data: { token: t.token }, width: '560px', maxWidth: '95vw' });
      },
      error: (e: unknown) => {
        this.creating.set(false);
        this.error.set(e);
      },
    });
  }

  revoke(token: ApiToken): void {
    if (!window.confirm(`Revoke "${token.name}"? Clients using it will stop working immediately.`)) return;
    this.revoking.set(token.id);
    this.api.deleteToken(token.id).subscribe({
      next: () => {
        this.revoking.set(null);
        this.notify.success('Token revoked');
        this.tokens.reload();
      },
      error: (e: unknown) => {
        this.revoking.set(null);
        this.notify.error(e instanceof Error ? e.message : 'Could not revoke the token');
      },
    });
  }
}
