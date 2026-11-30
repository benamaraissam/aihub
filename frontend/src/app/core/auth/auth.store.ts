import { Injectable, signal } from '@angular/core';
import { AuthConfig } from '../api/models';

/**
 * Low-level auth state shared by the OIDC config loader and the HTTP interceptor.
 * Kept free of dependencies so it can be injected anywhere without DI cycles.
 */
@Injectable({ providedIn: 'root' })
export class AuthStore {
  /** Provider settings served by `GET /api/auth/config`. */
  readonly config = signal<AuthConfig | null>(null);
  /** Current access token (null when signed out). */
  readonly accessToken = signal<string | null>(null);
}
