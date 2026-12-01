import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  signal,
} from '@angular/core';
import { Router } from '@angular/router';
import { AuthProvider } from '../../core/api/models';
import { AuthService, safeReturnTo } from '../../core/auth/auth.service';

/**
 * Full-screen login (same layout and behaviour as Agentic): product aside + "Welcome back" card with one button per
 * identity provider (Microsoft, Duende, …). Clicking a button starts Authorization Code + PKCE at that provider; the
 * store never sees a password. The development issuer, when enabled, is offered separately as "local only".
 */
@Component({
  selector: 'app-login-page',
  templateUrl: './login.page.html',
  styleUrl: './login.page.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LoginPage {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  /** Page to open after signing in (set by the auth guard). */
  readonly returnUrl = input<string | undefined>();
  /** Provider to start right away (set when the login restarts on the provider's redirect origin). */
  readonly provider = input<string | undefined>();
  /** `1` when the previous session expired. */
  readonly sessionExpired = input(false, {
    transform: (v: string | boolean | undefined) => v === true || v === '1' || v === 'true',
  });

  protected readonly redirecting = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly loading = computed(() => this.auth.isLoading() || this.redirecting() !== null);
  protected readonly enterprise = computed(() =>
    this.auth.providers().filter((p) => p.type !== 'dev'),
  );
  protected readonly dev = computed(
    () => this.auth.providers().find((p) => p.type === 'dev') ?? null,
  );
  protected readonly features = [
    'Reviewed MCP servers, hosted or remote',
    'Secure sign-in with Azure or Duende',
    'Agent Skills for Claude, Cursor & VS Code',
  ];

  private autoStarted = false;

  constructor() {
    effect(() => {
      if (this.auth.isAuthenticated()) {
        void this.router.navigateByUrl(safeReturnTo(this.returnUrl()), { replaceUrl: true });
      }
    });
    effect(() => {
      const name = this.provider()?.toLowerCase();
      const target = name ? this.auth.providers().find((p) => p.name.toLowerCase() === name) : undefined;
      if (target && !this.autoStarted && !this.auth.isLoading() && !this.auth.isAuthenticated()) {
        this.autoStarted = true;
        void this.loginWith(target);
      }
    });
  }

  protected async loginWith(provider: AuthProvider): Promise<void> {
    this.error.set(null);
    this.redirecting.set(provider.name);
    try {
      await this.auth.signInWith(provider.name, safeReturnTo(this.returnUrl()));
    } catch (e) {
      this.error.set(
        e instanceof Error ? e.message : `Failed to start ${provider.display_name} sign-in`,
      );
      this.redirecting.set(null);
    }
  }
}
