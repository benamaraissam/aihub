import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  OnInit,
  inject,
  signal,
} from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';

const STEPS = [
  'Clearing session data…',
  'Revoking local tokens…',
  'Cleaning up resources…',
  'Redirecting to login…',
];

/** "Signing out" screen (Agentic behaviour): progress while the session is cleared, then back to the login page. */
@Component({
  selector: 'app-logout-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div
      class="relative flex h-screen items-center justify-center overflow-hidden bg-gradient-to-br from-slate-900 via-indigo-950 to-slate-900 p-4"
    >
      <div
        class="pointer-events-none absolute -right-40 -top-40 h-80 w-80 animate-pulse rounded-full bg-indigo-500/20 blur-3xl"
        aria-hidden="true"
      ></div>
      <div
        class="pointer-events-none absolute -bottom-40 -left-40 h-80 w-80 animate-pulse rounded-full bg-fuchsia-500/20 blur-3xl"
        aria-hidden="true"
      ></div>
      <div class="relative z-10 w-full max-w-md text-center">
        <div
          class="mx-auto mb-8 flex h-20 w-20 items-center justify-center rounded-3xl bg-gradient-to-br from-indigo-500 to-fuchsia-600 shadow-2xl"
        >
          <svg
            class="h-10 w-10 text-white"
            fill="none"
            stroke="currentColor"
            viewBox="0 0 24 24"
            aria-hidden="true"
          >
            <path
              stroke-linecap="round"
              stroke-linejoin="round"
              stroke-width="2"
              d="M17 16l4-4m0 0l-4-4m4 4H7m6 4v1a3 3 0 01-3 3H6a3 3 0 01-3-3V7a3 3 0 013-3h4a3 3 0 013 3v1"
            />
          </svg>
        </div>
        <div
          class="rounded-3xl border border-white/20 bg-white/10 p-10 shadow-2xl backdrop-blur-xl"
          role="status"
          aria-live="polite"
        >
          <h1 class="mb-3 text-3xl font-bold text-white">Signing Out</h1>
          <p class="mb-8 text-slate-300">
            Please wait while we securely sign you out of your account.
          </p>
          <div class="mb-4 h-2 w-full rounded-full bg-white/15">
            <div
              class="h-2 rounded-full bg-gradient-to-r from-indigo-400 to-fuchsia-500 transition-all duration-300 ease-out"
              [style.width.%]="progress()"
            ></div>
          </div>
          <p class="text-sm text-slate-400">{{ message() }}</p>
        </div>
      </div>
    </div>
  `,
})
export class LogoutPage implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly progress = signal(0);
  protected readonly message = signal(STEPS[0]);

  ngOnInit(): void {
    const started = Date.now();
    const duration = 1200;
    const timer = window.setInterval(() => {
      const ratio = Math.min(1, (Date.now() - started) / duration);
      this.progress.set(Math.round(ratio * 100));
      this.message.set(STEPS[Math.min(STEPS.length - 1, Math.floor(ratio * STEPS.length))]);
      if (ratio >= 1) {
        window.clearInterval(timer);
        void this.auth.signOut();
      }
    }, 80);
    this.destroyRef.onDestroy(() => window.clearInterval(timer));
  }
}
