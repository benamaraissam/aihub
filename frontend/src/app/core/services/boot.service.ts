import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../api/api.service';
import { AuthService } from '../auth/auth.service';
import { AuthStore } from '../auth/auth.store';
import { AppConfigService } from '../config/app-config.service';

/** Startup sequence: runtime config → `/api/auth/config` → OIDC `checkAuth` (handles the callback). Never throws. */
@Injectable({ providedIn: 'root' })
export class BootService {
  private readonly config = inject(AppConfigService);
  private readonly api = inject(ApiService);
  private readonly store = inject(AuthStore);
  private readonly auth = inject(AuthService);

  readonly error = signal<string | null>(null);

  async start(): Promise<void> {
    try {
      await this.config.load();
      this.store.config.set(await firstValueFrom(this.api.authConfig()));
    } catch (e) {
      this.error.set(e instanceof Error ? e.message : 'Cannot reach the MCP Store API.');
      this.auth.isLoading.set(false);
      return;
    }
    await this.auth.init();
  }
}
