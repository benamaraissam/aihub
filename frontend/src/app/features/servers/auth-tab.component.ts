import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { ServerDetail } from '../../core/api/models';
import { IconComponent } from '../../shared/icon/icon.component';

@Component({
  selector: 'app-auth-tab',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let s = server();
    @let v = s.latest_version;
    @switch (s.auth_type) {
      @case ('none') {
        <p class="text-sm text-ink-tertiary">This server does not require authentication.</p>
      }
      @case ('api_key') {
        <div class="space-y-4 text-sm">
          <p class="text-ink-tertiary">This server is configured through environment variables / headers. Secrets are never stored by the store.</p>
          @if (v && (v.env_vars.length || v.headers.length)) {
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
        </div>
      }
      @default {
        <div class="space-y-5 text-sm">
          <div class="alert alert-info">
            <app-icon name="shield-check" [size]="20" class="mt-0.5" />
            <div>
              <p class="font-medium">OAuth 2.0 protected resource</p>
              <p>
                Clients discover the authorization server through <code class="code-inline">/.well-known/oauth-protected-resource</code> (RFC 9728),
                register dynamically if supported, and run an Authorization Code + PKCE flow. Tokens are bound to the resource (RFC 8707).
              </p>
            </div>
          </div>
          @if (s.oauth_metadata; as m) {
            <dl class="grid gap-3 sm:grid-cols-2">
              <div class="rounded-lg border border-line-light p-3">
                <dt class="section-title">Resource</dt>
                <dd class="mt-1 break-all font-mono text-xs text-ink">{{ m.resource ?? v?.remote_url }}</dd>
              </div>
              <div class="rounded-lg border border-line-light p-3">
                <dt class="section-title">Authorization servers</dt>
                <dd class="mt-1 space-y-1 font-mono text-xs text-ink">
                  @for (a of m.authorization_servers; track a) {
                    <div class="break-all">{{ a }}</div>
                  }
                </dd>
              </div>
              <div class="rounded-lg border border-line-light p-3 sm:col-span-2">
                <dt class="section-title">Scopes</dt>
                <dd class="mt-1 flex flex-wrap gap-1">
                  @for (sc of m.scopes_supported; track sc) {
                    <span class="badge badge-secondary font-mono">{{ sc }}</span>
                  } @empty {
                    <span class="text-ink-tertiary">not declared</span>
                  }
                </dd>
              </div>
            </dl>
          } @else {
            <p class="text-ink-tertiary">The publisher did not declare resource metadata; clients will probe the remote URL.</p>
          }
        </div>
      }
    }
  `,
})
export class AuthTabComponent {
  readonly server = input.required<ServerDetail>();
}
