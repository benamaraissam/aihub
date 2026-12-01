import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';

/**
 * OIDC redirect target (`/auth/callback/{provider}`). The code exchange already ran in `AuthService.init()` during
 * app initialisation; this page only forwards to the requested page or explains what went wrong.
 */
@Component({
  selector: 'app-callback-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <main class="flex h-screen items-center justify-center bg-surface-ground p-6">
      @if (auth.callbackError() && !auth.isAuthenticated()) {
        <div
          class="w-full max-w-md rounded-2xl border border-line bg-surface-card p-8 text-center shadow-xl"
          role="alert"
        >
          <div
            class="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-error-50 text-error-600 dark:bg-error-900/30 dark:text-error-400"
          >
            <svg
              width="22"
              height="22"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              stroke-width="2"
              stroke-linecap="round"
              aria-hidden="true"
            >
              <circle cx="12" cy="12" r="10" />
              <path d="M12 8v4M12 16h.01" />
            </svg>
          </div>
          <h1 class="text-lg font-semibold text-ink">{{ providerLabel() }} sign-in failed</h1>
          <p class="mt-2 text-sm text-ink-secondary" data-testid="callback-error">
            {{ auth.callbackError() }}
          </p>
          <button
            type="button"
            class="btn btn-gradient mt-6 w-full justify-center"
            (click)="goToLogin()"
          >
            Back to login
          </button>
        </div>
      } @else {
        <div class="flex flex-col items-center gap-4 text-center">
          <span
            class="h-9 w-9 animate-spin rounded-full border-[3px] border-primary-500 border-r-transparent"
            aria-hidden="true"
          ></span>
          <p class="text-sm text-ink-secondary">Completing {{ providerLabel() }} sign-in…</p>
        </div>
      }
    </main>
  `,
})
export class CallbackPage implements OnInit {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly provider = input<string | undefined>();

  protected readonly providerLabel = computed(() => {
    const name = this.provider();
    return (
      this.auth.providers().find((p) => p.name.toLowerCase() === name?.toLowerCase())?.displayName ??
      this.auth.activeProvider()?.displayName ??
      'Single sign-on'
    );
  });

  ngOnInit(): void {
    if (this.auth.isAuthenticated()) {
      void this.router.navigateByUrl(this.auth.consumeReturnTo(), { replaceUrl: true });
    } else if (!this.auth.callbackError()) {
      // Opened directly without a pending sign-in.
      void this.router.navigate(['/login'], { replaceUrl: true });
    }
  }

  protected goToLogin(): void {
    this.auth.callbackError.set(null);
    void this.router.navigate(['/login'], { replaceUrl: true });
  }
}
