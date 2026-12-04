import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { OidcSecurityService } from 'angular-auth-oidc-client';
import { firstValueFrom } from 'rxjs';
import { ApiError } from '../api/api-error';
import { ApiService } from '../api/api.service';
import { AuthProvider, Me, SessionToken } from '../api/models';
import { AuthStore } from './auth.store';
import { CALLBACK_PATH, callbackProvider, isPublicAuthPath, providerForCallback, providersOf, redirectUriOf } from './oidc-config.loader';

const RETURN_KEY = 'mcp-store:returnTo';
const PROVIDER_KEY = 'mcp-store:auth-provider';
const SESSION_KEY = 'mcp-store:session';

interface StoredSession {
  token: string;
  expiresAt: number;
  provider: string;
}

/**
 * Session facade, same flow as Agentic: the login page sends the user to an identity provider (Authorization Code +
 * PKCE), the callback trades the provider's ID token for a **store session token** (`POST /api/auth/{provider}/token`),
 * and that token authenticates every API call until it expires — then the user is sent back to the login page.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly oidc = inject(OidcSecurityService);
  private readonly api = inject(ApiService);
  private readonly store = inject(AuthStore);
  private readonly router = inject(Router);

  readonly config = this.store.config.asReadonly();
  /** Enabled sign-in providers, in button order. */
  readonly providers = computed(() => providersOf(this.store.config()));
  /** Provider of the current (or last) session. */
  readonly activeProvider = computed<AuthProvider | null>(() => {
    const providers = this.providers();
    const name = this.providerName();
    return providers.find((p) => p.name.toLowerCase() === name?.toLowerCase()) ?? providers[0] ?? null;
  });
  /** The local development issuer is offered (never in production). */
  readonly devSignInEnabled = computed(() => this.providers().some((p) => p.kind === 'dev'));

  readonly isAuthenticated = signal(false);
  /** True until the initial session restore / callback exchange completed. */
  readonly isLoading = signal(true);
  readonly me = signal<Me | null>(null);
  readonly meLoading = signal(false);
  readonly isAdmin = computed(() => !!this.me()?.is_admin);
  readonly displayName = computed(() => {
    const me = this.me();
    return me?.display_name || me?.username || null;
  });
  /** Error of the last provider callback, if any. */
  readonly callbackError = signal<string | null>(null);

  private mePromise: Promise<Me | null> | null = null;
  private expiryTimer: ReturnType<typeof setTimeout> | null = null;
  private readonly providerName = signal<string | null>(callbackProvider(window.location.pathname) ?? readStorage(localStorage, PROVIDER_KEY));

  /** Runs once at startup (after the auth config is loaded): completes a pending callback or restores the session. */
  async init(): Promise<void> {
    try {
      if (window.location.pathname.startsWith(CALLBACK_PATH)) {
        await this.completeCallback();
      } else {
        const session = readSession();
        if (session) {
          this.applySession(session);
          await this.loadMe();
        }
      }
    } catch (e) {
      this.callbackError.set(e instanceof Error ? e.message : 'Sign-in failed');
      this.clearSession();
    } finally {
      this.isLoading.set(false);
    }
  }

  /** Opens the login page; `returnTo` is restored after signing in. */
  signIn(returnTo?: string): void {
    const target = safeReturnTo(returnTo ?? this.router.url ?? '/');
    void this.router.navigate(['/login'], { queryParams: target === '/' ? {} : { returnUrl: target } });
  }

  /**
   * Starts the Authorization Code + PKCE redirect at the given provider. Rejects (instead of failing silently inside
   * the OIDC library) when the provider's discovery document cannot be loaded.
   *
   * When the provider's registered redirect URI is on another origin (e.g. `localhost` vs `127.0.0.1`), the PKCE state
   * would be stored where the callback cannot read it: the login restarts on that origin instead.
   */
  async signInWith(provider: string, returnTo = '/'): Promise<void> {
    const target = this.providers().find((p) => p.name.toLowerCase() === provider.toLowerCase());
    if (!target) {
      throw new Error(`Unknown sign-in provider "${provider}".`);
    }
    const redirectOrigin = new URL(redirectUriOf(target, window.location.origin)).origin;
    if (redirectOrigin !== window.location.origin) {
      const query = new URLSearchParams({ provider: target.name });
      const back = safeReturnTo(returnTo);
      if (back !== '/') {
        query.set('returnUrl', back);
      }
      window.location.assign(`${redirectOrigin}/login?${query.toString()}`);
      return;
    }
    await assertReachable(target);
    writeStorage(sessionStorage, RETURN_KEY, safeReturnTo(returnTo));
    writeStorage(localStorage, PROVIDER_KEY, target.name);
    this.providerName.set(target.name);
    this.oidc.authorize(target.name);
  }

  /** Where to go after a successful callback. */
  consumeReturnTo(): string {
    try {
      const value = sessionStorage.getItem(RETURN_KEY);
      sessionStorage.removeItem(RETURN_KEY);
      return safeReturnTo(value);
    } catch {
      return '/';
    }
  }

  /**
   * Ends the store session and opens the login page. The store forgets the renewable sign-in it kept for the website
   * (best effort); the provider session itself is kept (Agentic behaviour).
   */
  async signOut(): Promise<void> {
    if (this.isAuthenticated()) {
      try {
        await firstValueFrom(this.api.logout());
      } catch {
        /* signing out locally must always work */
      }
    }
    this.clearSession();
    await this.router.navigate(['/login'], { replaceUrl: true });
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

  /** Provider redirect back: code exchange at the provider, then ID token → store session. */
  private async completeCallback(): Promise<void> {
    const params = new URLSearchParams(window.location.search);
    const providerError = params.get('error_description') ?? params.get('error');
    if (providerError) {
      this.callbackError.set(providerError);
      return;
    }
    const target = providerForCallback(this.providers(), window.location.pathname) ?? this.activeProvider();
    if (!target) {
      this.callbackError.set(`Unknown sign-in provider "${callbackProvider(window.location.pathname) ?? ''}".`);
      return;
    }
    this.providerName.set(target.name);

    const result = await firstValueFrom(this.oidc.checkAuth(window.location.href, target.name));
    if (!result.isAuthenticated || (!result.idToken && !result.accessToken)) {
      this.callbackError.set(result.errorMessage || `${target.displayName} sign-in did not return a token.`);
      return;
    }

    let session: SessionToken;
    try {
      session = await firstValueFrom(this.api.exchangeToken(target.name, { id_token: result.idToken || undefined, access_token: result.accessToken || undefined }));
    } catch (e) {
      this.callbackError.set(e instanceof ApiError ? e.message : `Could not open a store session after ${target.displayName} sign-in.`);
      return;
    } finally {
      // The provider tokens were only needed for the exchange.
      this.oidc.logoffLocal(target.name);
    }

    const stored: StoredSession = { token: session.token, expiresAt: Date.parse(session.expires_at), provider: session.provider };
    writeStorage(localStorage, SESSION_KEY, JSON.stringify(stored));
    this.applySession(stored);
    await this.loadMe();
  }

  private applySession(session: StoredSession): void {
    this.providerName.set(session.provider);
    this.store.accessToken.set(session.token);
    this.isAuthenticated.set(true);
    if (this.expiryTimer) {
      clearTimeout(this.expiryTimer);
    }
    // setTimeout overflows above ~24.8 days; sessions are hours long.
    const delay = Math.min(session.expiresAt - Date.now(), 2_000_000_000);
    this.expiryTimer = setTimeout(() => this.expire(), Math.max(0, delay));
  }

  private clearSession(): void {
    if (this.expiryTimer) {
      clearTimeout(this.expiryTimer);
      this.expiryTimer = null;
    }
    removeStorage(localStorage, SESSION_KEY);
    this.oidc.logoffLocalMultiple();
    this.store.accessToken.set(null);
    this.isAuthenticated.set(false);
    this.me.set(null);
    this.mePromise = null;
  }

  /** The session expired (or the API rejected it): back to the login page with a notice. */
  private expire(): void {
    this.clearSession();
    if (isPublicAuthPath(window.location.pathname)) {
      return;
    }
    const returnUrl = safeReturnTo(this.router.url);
    void this.router.navigate(['/login'], { queryParams: { sessionExpired: 1, ...(returnUrl === '/' ? {} : { returnUrl }) } });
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
          // Revoked user, rotated key, expired session: drop it.
          this.expire();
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

export function safeReturnTo(value: string | null | undefined): string {
  return !!value && value.startsWith('/') && !value.startsWith('//') && !isPublicAuthPath(value) ? value : '/';
}

async function assertReachable(provider: AuthProvider): Promise<void> {
  const url = `${provider.authority.replace(/\/+$/, '')}/.well-known/openid-configuration`;
  let ok = false;
  try {
    ok = (await fetch(url, { cache: 'no-store' })).ok;
  } catch {
    ok = false;
  }
  if (!ok) {
    throw new Error(`Could not reach ${provider.displayName} at ${provider.authority}. Check that it is running and configured for this store.`);
  }
}

function readSession(): StoredSession | null {
  const raw = readStorage(localStorage, SESSION_KEY);
  if (!raw) {
    return null;
  }
  try {
    const session = JSON.parse(raw) as StoredSession;
    if (typeof session.token === 'string' && typeof session.expiresAt === 'number' && session.expiresAt > Date.now() + 5_000) {
      return session;
    }
  } catch {
    /* corrupt entry */
  }
  removeStorage(localStorage, SESSION_KEY);
  return null;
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

function removeStorage(storage: Storage, key: string): void {
  try {
    storage.removeItem(key);
  } catch {
    /* storage unavailable */
  }
}
