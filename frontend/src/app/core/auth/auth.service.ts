import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { EventTypes, OidcSecurityService, PublicEventsService } from 'angular-auth-oidc-client';
import { filter, firstValueFrom } from 'rxjs';
import { ApiError } from '../api/api-error';
import { ApiService } from '../api/api.service';
import { Me } from '../api/models';
import { AuthStore } from './auth.store';
import { CALLBACK_PATH } from './oidc-config.loader';

const RETURN_KEY = 'mcp-store:returnTo';

/** Session facade: OIDC Authorization Code + PKCE, current user (`/api/auth/me`), sign in/out. */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly oidc = inject(OidcSecurityService);
  private readonly events = inject(PublicEventsService);
  private readonly api = inject(ApiService);
  private readonly store = inject(AuthStore);
  private readonly router = inject(Router);

  readonly config = this.store.config.asReadonly();
  readonly isAuthenticated = signal(false);
  /** True until the initial `checkAuth` (including a callback code exchange) completed. */
  readonly isLoading = signal(true);
  readonly me = signal<Me | null>(null);
  readonly meLoading = signal(false);
  readonly isAdmin = computed(() => !!this.me()?.is_admin);
  readonly displayName = computed(() => {
    const me = this.me();
    return me?.display_name || me?.username || null;
  });
  /** Error returned by the identity provider on the callback, if any. */
  readonly callbackError = signal<string | null>(null);

  private mePromise: Promise<Me | null> | null = null;

  /** Runs once at startup (after the auth config is loaded): processes a pending callback and restores the session. */
  async init(): Promise<void> {
    try {
      const result = await firstValueFrom(this.oidc.checkAuth());
      if (!result.isAuthenticated && result.errorMessage && window.location.pathname === CALLBACK_PATH) {
        this.callbackError.set(result.errorMessage);
      }
      await this.sync(result.isAuthenticated);
    } catch (e) {
      this.callbackError.set(e instanceof Error ? e.message : 'Sign-in failed');
      await this.sync(false);
    } finally {
      this.isLoading.set(false);
    }

    this.events
      .registerForEvents()
      .pipe(
        filter((e) =>
          [EventTypes.NewAuthenticationResult, EventTypes.TokenExpired, EventTypes.SilentRenewFailed, EventTypes.UserDataChanged].includes(e.type),
        ),
      )
      .subscribe(() => void this.refreshFromOidc());
  }

  /** Starts the Authorization Code + PKCE redirect; `returnTo` is restored after the callback. */
  signIn(returnTo?: string): void {
    const target = returnTo ?? this.router.url ?? '/';
    try {
      sessionStorage.setItem(RETURN_KEY, target.startsWith(CALLBACK_PATH) ? '/' : target);
    } catch {
      /* storage unavailable */
    }
    this.oidc.authorize();
  }

  /** Where to go after a successful callback. */
  consumeReturnTo(): string {
    try {
      const value = sessionStorage.getItem(RETURN_KEY);
      sessionStorage.removeItem(RETURN_KEY);
      return value && value.startsWith('/') && !value.startsWith('//') ? value : '/';
    } catch {
      return '/';
    }
  }

  /** RP-initiated logout at the provider; falls back to a local logout. */
  async signOut(): Promise<void> {
    try {
      await firstValueFrom(this.oidc.logoff(), { defaultValue: null });
    } catch {
      this.oidc.logoffLocal();
    }
    await this.sync(false);
    if (window.location.pathname !== '/') {
      void this.router.navigateByUrl('/');
    }
  }

  /** Resolves the current user, loading `/api/auth/me` if needed (used by the admin guard). */
  ensureMe(): Promise<Me | null> {
    if (!this.isAuthenticated()) {
      return Promise.resolve(null);
    }
    if (this.me()) {
      return Promise.resolve(this.me());
    }
    return this.loadMe();
  }

  private async refreshFromOidc(): Promise<void> {
    const authenticated = await firstValueFrom(this.oidc.isAuthenticated(), { defaultValue: false });
    await this.sync(authenticated);
  }

  private async sync(authenticated: boolean): Promise<void> {
    const token = authenticated ? await firstValueFrom(this.oidc.getAccessToken(), { defaultValue: '' }) : '';
    const previous = this.store.accessToken();
    this.store.accessToken.set(token || null);
    this.isAuthenticated.set(!!token);
    if (!token) {
      this.me.set(null);
      this.mePromise = null;
    } else if (token !== previous && !this.me()) {
      await this.loadMe();
    }
  }

  private loadMe(): Promise<Me | null> {
    this.mePromise ??= (async () => {
      this.meLoading.set(true);
      try {
        const me = await firstValueFrom(this.api.me());
        this.me.set(me);
        return me;
      } catch (e) {
        if (e instanceof ApiError && e.status === 401) {
          // The API rejected the stored token (revoked, key rotated, issuer changed): drop the stale session.
          this.oidc.logoffLocal();
          this.store.accessToken.set(null);
          this.isAuthenticated.set(false);
        }
        this.me.set(null);
        return null;
      } finally {
        this.meLoading.set(false);
        this.mePromise = null;
      }
    })();
    return this.mePromise;
  }
}
