import { Injectable, signal } from '@angular/core';
import { AppConfig } from './app-config.model';

/** Loads `assets/config.json` before bootstrap (see `provideAppInitializer` in app.config.ts). */
@Injectable({ providedIn: 'root' })
export class AppConfigService {
  private readonly config = signal<AppConfig | null>(null);

  async load(url = 'assets/config.json'): Promise<void> {
    const res = await fetch(url, { cache: 'no-store' });
    if (!res.ok) {
      throw new Error(`Failed to load ${url} (HTTP ${res.status}).`);
    }
    this.set((await res.json()) as Partial<AppConfig>);
  }

  /** Applies a configuration directly (used by tests and by `load`). */
  set(config: Partial<AppConfig>): void {
    const apiBaseUrl = (config.apiBaseUrl ?? '').trim().replace(/\/+$/, '');
    this.config.set({ apiBaseUrl });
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
