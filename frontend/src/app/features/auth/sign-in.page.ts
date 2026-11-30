import { ChangeDetectionStrategy, Component, effect, inject, input } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { EmptyStateComponent } from '../../shared/components/empty-state.component';
import { IconComponent } from '../../shared/icon/icon.component';

/** Shown by `authGuard` instead of a protected page. */
@Component({
  selector: 'app-sign-in-page',
  imports: [EmptyStateComponent, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page-body flex items-center justify-center">
      <div class="w-full max-w-lg">
    <app-empty-state icon="lock-keyhole" title="Sign in required" description="Authenticate with your organisation's identity provider to continue.">
      <button type="button" class="btn btn-gradient" (click)="auth.signIn(target())" [disabled]="auth.isLoading()">
        <app-icon name="log-in" [size]="16" /> Sign in
      </button>
    </app-empty-state>
      </div>
    </div>
  `,
})
export class SignInPage {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly returnTo = input<string | undefined>();

  constructor() {
    effect(() => {
      if (this.auth.isAuthenticated()) {
        void this.router.navigateByUrl(this.target(), { replaceUrl: true });
      }
    });
  }

  protected target(): string {
    const value = this.returnTo();
    return value && value.startsWith('/') && !value.startsWith('//') ? value : '/';
  }
}
