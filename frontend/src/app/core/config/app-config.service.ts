import { Injectable, signal } from '@angular/core';
import { AppConfig, AppConfigFile } from './app-config.model';

/** Loads `assets/config.json` before bootstrap (see `provideAppInitializer` in app.config.ts). */
@Injectable({ providedIn: 'root' })
export class AppConfigService {
  private readonly config = signal<AppConfig | null>(null);

  async load(url = 'assets/config.json'): Promise<void> {
    const res = await fetch(url, { cache: 'no-store' });
    if (!res.ok) {
      throw new Error(`Failed to load ${url} (HTTP ${res.status}).`);
    }
    this.set((await res.json()) as AppConfigFile);
  }

  /** Applies a configuration directly (used by tests and by `load`): `apiUrl` wins, minus its `/api` suffix. */
  set(config: AppConfigFile): void {
    const apiBaseUrl = (config.apiUrl !== undefined ? config.apiUrl.trim().replace(/\/+$/, '').replace(/\/api$/, '') : (config.apiBaseUrl ?? '').trim()).replace(/\/+$/, '');
    this.config.set({ production: config.production ?? false, apiBaseUrl });
  }

  /** `production` flag of `config.json`. */
  get production(): boolean {
    return this.config()?.production ?? false;
  }

  /** Base used to build API URLs; `''` means same origin (relative URLs). */
  get apiBase(): string {
    const config = this.config();
    if (!config) {
      throw new Error('App config not loaded yet.');
    }
    return config.apiBaseUrl;
  }

  /** Absolute origin of the API, for display and copy/paste snippets. */
  get apiOrigin(): string {
    return this.apiBase || window.location.origin;
  }

  /** Builds an API URL from a path such as `/api/servers`. */
  url(path: string): string {
    return `${this.apiBase}${path.startsWith('/') ? path : `/${path}`}`;
  }

  /** True when `url` targets the API (absolute or relative), used by the auth interceptor. */
  isApiUrl(url: string): boolean {
    const target = new URL(url, window.location.origin);
    const base = new URL(this.apiOrigin);
    return target.origin === base.origin;
  }
}
