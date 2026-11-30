import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { Router } from '@angular/router';
import { AuthProvider } from '../../core/api/models';
import { AuthService } from '../../core/auth/auth.service';
import { SpinnerComponent } from '../../shared/components/spinner.component';
import { IconComponent } from '../../shared/icon/icon.component';

/**
 * Provider choice (Agentic style): "Continue with Microsoft / Duende / …" buttons that start Authorization Code + PKCE
 * at the chosen identity provider. The store never sees a password. The development issuer, when enabled, is offered
 * separately and clearly marked as local only.
 */
@Component({
  selector: 'app-sign-in-page',
  imports: [IconComponent, SpinnerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page-body flex items-center justify-center">
      <div class="card grid w-full max-w-4xl overflow-hidden p-0 lg:grid-cols-[1.05fr_1fr]">
        <aside class="relative hidden overflow-hidden bg-gradient-to-br from-indigo-600 via-violet-600 to-fuchsia-600 p-10 text-white lg:flex lg:flex-col" aria-label="MCP Store">
          <div class="pointer-events-none absolute -right-24 -top-24 h-72 w-72 rounded-full bg-white/10 blur-3xl" aria-hidden="true"></div>
          <div class="pointer-events-none absolute -bottom-28 -left-16 h-72 w-72 rounded-full bg-fuchsia-300/20 blur-3xl" aria-hidden="true"></div>
          <div class="relative flex items-center gap-3">
            <span class="flex h-10 w-10 items-center justify-center rounded-xl bg-white/15 ring-1 ring-white/25">
              <img src="assets/mcp-store-mark.svg" width="28" height="28" alt="" />
            </span>
            <span class="text-lg font-semibold tracking-tight">MCP Store</span>
          </div>
          <div class="relative mt-auto space-y-5 pt-16">
            <h2 class="text-2xl font-semibold leading-tight tracking-tight">Your organisation's registry of MCP servers and Agent Skills</h2>
            <p class="text-sm text-white/80">Publish, review and install servers and skills with your company account.</p>
            <ul class="space-y-2.5 text-sm">
              @for (f of features; track f) {
                <li class="flex items-center gap-2.5">
                  <span class="flex h-5 w-5 shrink-0 items-center justify-center rounded-full bg-white/20"><app-icon name="check" [size]="12" /></span>
                  {{ f }}
                </li>
              }
            </ul>
          </div>
        </aside>

        <section class="flex flex-col justify-center gap-6 p-6 sm:p-10" aria-labelledby="sign-in-title">
          <div>
            <h1 id="sign-in-title" class="text-xl font-semibold tracking-tight text-ink">Sign in to MCP Store</h1>
            <p class="mt-1 text-sm text-ink-tertiary">Continue with your organisation's identity provider.</p>
          </div>

          @if (error() ?? auth.callbackError(); as message) {
            <div class="alert alert-error text-sm" role="alert" data-testid="sign-in-error">
              <app-icon name="circle-alert" [size]="16" /> <span>{{ message }}</span>
            </div>
          }

          @if (auth.isLoading()) {
            <div class="flex items-center gap-2 text-sm text-ink-tertiary"><app-spinner [size]="16" /> Loading sign-in options…</div>
          } @else if (!auth.providers().length) {
            <div class="alert alert-warning text-sm" role="status">
              <app-icon name="triangle-alert" [size]="16" />
              <span>No sign-in provider is configured. Enable one under <code class="code-inline">Auth:Providers</code> on the API.</span>
            </div>
          } @else {
            @if (enterprise().length) {
              <div class="space-y-3" role="group" aria-label="Sign-in providers">
                @for (p of enterprise(); track p.name) {
                  <button
                    type="button"
                    class="group flex w-full items-center gap-3 rounded-xl border border-line bg-surface-card px-4 py-3 text-left text-sm font-medium text-ink shadow-sm transition hover:border-primary-300 hover:bg-surface-hover disabled:cursor-wait disabled:opacity-60 dark:hover:border-primary-700"
                    [attr.data-testid]="'sign-in-' + p.name"
                    [disabled]="redirecting() !== null"
                    (click)="continueWith(p)"
                  >
                    <span class="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-surface-hover ring-1 ring-line-light">
                      @switch (p.type) {
                        @case ('azuread') {
                          <svg width="18" height="18" viewBox="0 0 24 24" aria-hidden="true">
                            <path fill="#F25022" d="M0 0h11.4v11.4H0z" /><path fill="#7FBA00" d="M12.6 0H24v11.4H12.6z" />
                            <path fill="#00A4EF" d="M0 12.6h11.4V24H0z" /><path fill="#FFB900" d="M12.6 12.6H24V24H12.6z" />
                          </svg>
                        }
                        @case ('duende') {
                          <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" class="text-primary-600 dark:text-primary-300" aria-hidden="true">
                            <path d="M12 3l8 4.5v9L12 21l-8-4.5v-9L12 3z" /><path d="M12 12l8-4.5M12 12v9M12 12L4 7.5" />
                          </svg>
                        }
                        @default {
                          <app-icon name="shield-check" [size]="18" svgClass="text-primary-600 dark:text-primary-300" />
                        }
                      }
                    </span>
                    <span class="min-w-0 flex-1">
                      <span class="block">Continue with {{ p.display_name }}</span>
                      <span class="block truncate text-xs font-normal text-ink-tertiary">{{ host(p) }}</span>
                    </span>
                    @if (redirecting() === p.name) {
                      <app-spinner [size]="16" />
                    } @else {
                      <app-icon name="arrow-right" [size]="16" svgClass="text-ink-tertiary transition group-hover:translate-x-0.5" />
                    }
                  </button>
                }
              </div>
            }

            @if (dev(); as d) {
              @if (enterprise().length) {
                <div class="flex items-center gap-3 text-xs text-ink-tertiary" aria-hidden="true">
                  <span class="h-px flex-1 bg-line"></span> local development <span class="h-px flex-1 bg-line"></span>
                </div>
              }
              <button
                type="button"
                class="btn btn-outline w-full justify-center"
                [attr.data-testid]="'sign-in-' + d.name"
                [disabled]="redirecting() !== null"
                (click)="continueWith(d)"
              >
                @if (redirecting() === d.name) {
                  <app-spinner [size]="14" />
                } @else {
                  <app-icon name="terminal" [size]="15" />
                }
                Continue with {{ d.display_name }}
                <span class="badge badge-warning ml-1">local only</span>
              </button>
            }
          }

          <p class="border-t border-line-light pt-4 text-xs leading-relaxed text-ink-tertiary">
            MCP Store never handles your password: you authenticate at your identity provider (OAuth 2.0 Authorization Code + PKCE).
            Administrator access comes from the roles it assigns you.
          </p>
        </section>
      </div>
    </div>
  `,
})
export class SignInPage {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly returnTo = input<string | undefined>();

  protected readonly redirecting = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly enterprise = computed(() => this.auth.providers().filter((p) => p.type !== 'dev'));
  protected readonly dev = computed(() => this.auth.providers().find((p) => p.type === 'dev') ?? null);
  protected readonly features = ['Single sign-on with Microsoft Entra ID or Duende', 'Roles mirrored from your identity provider', 'Personal access tokens for CLIs and CI'];

  constructor() {
    effect(() => {
      if (this.auth.isAuthenticated()) {
        void this.router.navigateByUrl(this.target(), { replaceUrl: true });
      }
    });
  }

  protected async continueWith(provider: AuthProvider): Promise<void> {
    this.error.set(null);
    this.redirecting.set(provider.name);
    try {
      await this.auth.signInWith(provider.name, this.target());
    } catch (e) {
      this.error.set(e instanceof Error ? e.message : `Could not start sign-in with ${provider.display_name}.`);
      this.redirecting.set(null);
    }
  }

  protected host(provider: AuthProvider): string {
    try {
      return new URL(provider.issuer).host;
    } catch {
      return provider.issuer;
    }
  }

  protected target(): string {
    const value = this.returnTo();
    return value && value.startsWith('/') && !value.startsWith('//') ? value : '/';
  }
}
