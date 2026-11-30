import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { SpinnerComponent } from '../../shared/components/spinner.component';

/** OIDC redirect target. The code exchange already ran in `AuthService.init()` during app initialisation. */
@Component({
  selector: 'app-callback-page',
  imports: [RouterLink, SpinnerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (auth.callbackError() && !auth.isAuthenticated()) {
      <div class="flex min-h-screen flex-col items-center justify-center gap-4 p-6 text-center" role="alert">
        <h1 class="text-xl font-semibold text-ink">Sign-in failed</h1>
        <p class="max-w-md text-sm text-error-600 dark:text-error-400">{{ auth.callbackError() }}</p>
        <div class="flex gap-2">
          <a routerLink="/" class="btn btn-outline">Back to the store</a>
          <button type="button" class="btn btn-gradient" (click)="auth.signIn('/')">Try again</button>
        </div>
      </div>
    } @else {
      <div class="flex min-h-screen flex-col items-center justify-center gap-3">
        <app-spinner [size]="28" />
        <p class="text-sm text-ink-tertiary">Completing sign-in…</p>
      </div>
    }
  `,
})
export class CallbackPage implements OnInit {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  ngOnInit(): void {
    if (this.auth.isAuthenticated()) {
      void this.router.navigateByUrl(this.auth.consumeReturnTo(), { replaceUrl: true });
    } else if (!this.auth.callbackError()) {
      // Opened directly without a pending sign-in.
      void this.router.navigateByUrl('/', { replaceUrl: true });
    }
  }
}
