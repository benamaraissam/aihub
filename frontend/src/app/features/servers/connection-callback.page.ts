import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { IconComponent } from '../../shared/icon/icon.component';

/**
 * Return point of "Connect my account" (per-user authorization at a server's own authorization server): the store relays
 * the code here and the signed-in user completes it, then goes back to the server page.
 */
@Component({
  selector: 'app-connection-callback-page',
  imports: [RouterLink, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page"><div class="page-body">
      <div class="mx-auto mt-16 max-w-md text-center">
        @if (error(); as message) {
          <div class="alert alert-error text-left" role="alert" data-testid="connection-error"><span><b>Connection failed:</b> {{ message }}</span></div>
          <a routerLink="/servers" class="btn btn-outline btn-sm mt-4"><app-icon name="arrow-left" [size]="14" /> Back to servers</a>
        } @else {
          <div class="skeleton mx-auto h-10 w-10 rounded-full" aria-hidden="true"></div>
          <p class="mt-4 text-sm text-ink-secondary" aria-live="polite">Connecting your account…</p>
        }
      </div>
    </div></div>
  `,
})
export class ConnectionCallbackPage implements OnInit {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  protected readonly error = signal<string | null>(null);

  ngOnInit(): void {
    const params = new URLSearchParams(window.location.search);
    const refused = params.get('error_description') ?? params.get('error');
    const code = params.get('code');
    const state = params.get('state');
    if (refused || !code || !state) {
      this.error.set(refused ?? 'The authorization server returned no code.');
      return;
    }
    this.api.completeConnection(code, state).subscribe({
      next: (r) => void this.router.navigateByUrl(r.return_path, { replaceUrl: true }),
      error: (e: unknown) => this.error.set(e instanceof Error ? e.message : 'Could not complete the connection'),
    });
  }
}
