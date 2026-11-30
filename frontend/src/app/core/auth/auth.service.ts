import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { EventTypes, OidcSecurityService, PublicEventsService } from 'angular-auth-oidc-client';
import { filter, firstValueFrom } from 'rxjs';
import { ApiError } from '../api/api-error';
import { ApiService } from '../api/api.service';
import { AuthProvider, Me } from '../api/models';
import { AuthStore } from './auth.store';
import { CALLBACK_PATH, providersOf } from './oidc-config.loader';

const RETURN_KEY = 'mcp-store:returnTo';
const PROVIDER_KEY = 'mcp-store:auth-provider';

/** Session facade: OIDC Authorization Code + PKCE against one of several providers, current user (`/api/auth/me`), sign in/out. */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly oidc = inject(OidcSecurityService);
  private readonly events = inject(PublicEventsService);
  private readonly api = inject(ApiService);
  private readonly store = inject(AuthStore);
  private readonly router = inject(Router);

  readonly config = this.store.config.asReadonly();
  /** Enabled sign-in providers, in button order. */
  readonly providers = computed(() => providersOf(this.store.config()));
  /** Provider of the current (or last) session; its OIDC config id is used for tokens, renewal and logout. */
  readonly activeProvider = computed<AuthProvider | null>(() => {
    const providers = this.providers();
    const name = this.providerName();
    return providers.find((p) => p.name === name) ?? providers[0] ?? null;
  });
  /** The local development issuer is offered (never in production). */
  readonly devSignInEnabled = computed(() => this.providers().some((p) => p.type === 'dev'));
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
  private readonly providerName = signal<string | null>(readStorage(localStorage, PROVIDER_KEY));

  private get configId(): string | undefined {
    return this.activeProvider()?.name;
  }

  /** Runs once at startup (after the auth config is loaded): processes a pending callback and restores the session. */
  async init(): Promise<void> {
    try {
      const result = await firstValueFrom(this.oidc.checkAuth(undefined, this.configId));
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

  /** Opens the sign-in page (provider choice); `returnTo` is restored after the callback. */
  signIn(returnTo?: string): void {
    const target = safeReturnTo(returnTo ?? this.router.url ?? '/');
    void this.router.navigate(['/sign-in'], { queryParams: target === '/' ? {} : { returnTo: target } });
  }

  /**
   * Starts the Authorization Code + PKCE redirect at the given provider. Rejects (instead of failing silently inside
   * the OIDC library) when the provider's discovery document cannot be loaded.
   */
  async signInWith(provider: string, returnTo = '/'): Promise<void> {
    const target = this.providers().find((p) => p.name === provider);
    if (!target) {
      throw new Error(`Unknown sign-in provider "${provider}".`);
    }
    await assertReachable(target);
    writeStorage(sessionStorage, RETURN_KEY, safeReturnTo(returnTo));
    writeStorage(localStorage, PROVIDER_KEY, provider);
    this.providerName.set(provider);
    this.oidc.authorize(provider);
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
      await firstValueFrom(this.oidc.logoff(this.configId), { defaultValue: null });
    } catch {
      this.oidc.logoffLocal(this.configId);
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
    const authenticated = await firstValueFrom(this.oidc.isAuthenticated(this.configId), { defaultValue: false });
    await this.sync(authenticated);
  }

  private async sync(authenticated: boolean): Promise<void> {
    const token = authenticated ? await firstValueFrom(this.oidc.getAccessToken(this.configId), { defaultValue: '' }) : '';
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
          this.oidc.logoffLocal(this.configId);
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

async function assertReachable(provider: AuthProvider): Promise<void> {
  const url = `${provider.issuer.replace(/\/+$/, '')}/.well-known/openid-configuration`;
  let ok = false;
  try {
    ok = (await fetch(url, { cache: 'no-store' })).ok;
  } catch {
    ok = false;
  }
  if (!ok) {
    throw new Error(`Could not reach ${provider.display_name} at ${provider.issuer}. Check that it is running and configured for this store.`);
  }
}

function safeReturnTo(value: string): string {
  return value.startsWith('/') && !value.startsWith('//') && !value.startsWith(CALLBACK_PATH) && !value.startsWith('/sign-in') ? value : '/';
}

function readStorage(storage: Storage, key: string): string | null {
  try {
    return storage.getItem(key);
  } catch {
    return null;
  }
}

function writeStorage(storage: Storage, key: string, value: string): void {
  try {
    storage.setItem(key, value);
  } catch {
    /* storage unavailable */
  }
}
