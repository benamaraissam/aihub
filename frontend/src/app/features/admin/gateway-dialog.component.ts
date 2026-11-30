import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { ApiError } from '../../core/api/api-error';
import { ApiService } from '../../core/api/api.service';
import { GatewayConfig, ServerSummary } from '../../core/api/models';
import { CodeBlockComponent } from '../../shared/components/code-block.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { IconComponent } from '../../shared/icon/icon.component';

export interface GatewayDialogData {
  server: ServerSummary;
}

interface EnvRow {
  key: string;
  value: string;
}

/** Hosts a stdio server (or wraps a remote one) on the store gateway, with server-side secrets. */
@Component({
  selector: 'app-gateway-dialog',
  imports: [FormsModule, MatDialogModule, MatSlideToggleModule, CodeBlockComponent, ErrorAlertComponent, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './gateway-dialog.component.html',
})
export class GatewayDialogComponent {
  private readonly api = inject(ApiService);
  private readonly ref = inject(MatDialogRef<GatewayDialogComponent, GatewayConfig>);
  protected readonly data = inject<GatewayDialogData>(MAT_DIALOG_DATA);

  protected readonly server = this.data.server;
  protected readonly remote = this.server.latest_version?.registry_type === 'remote';
  /** Variables (stdio) or headers (remote) declared by the publisher. */
  protected readonly declared: string[] = this.remote
    ? (this.server.latest_version?.headers ?? []).map((h) => h.name).filter(Boolean)
    : (this.server.latest_version?.env_vars ?? []).map((e) => e.name);

  protected readonly config = rxResource({ stream: () => this.api.gateway(this.server.id) });
  protected readonly enabled = signal(false);
  protected readonly rows = signal<EnvRow[]>([]);
  protected readonly remove = signal<string[]>([]);
  protected readonly saving = signal(false);
  protected readonly saveError = signal<unknown>(null);

  protected readonly notAvailable = computed(() => {
    const e = this.config.error();
    return e instanceof ApiError && (e.status === 404 || e.status === 405 || e.status === 501);
  });

  protected readonly undeclaredMissing = computed(() => {
    if (!this.config.hasValue()) return [];
    const known = new Set([...this.config.value().env_keys, ...this.rows().map((r) => r.key)]);
    return this.declared.filter((n) => !known.has(n));
  });

  constructor() {
    effect(() => {
      if (this.config.hasValue()) {
        this.enabled.set(this.config.value().enabled);
      }
    });
  }

  protected prefill(): void {
    this.rows.update((rows) => [...rows, ...this.undeclaredMissing().map((key) => ({ key, value: '' }))]);
  }

  protected addRow(): void {
    this.rows.update((rows) => [...rows, { key: '', value: '' }]);
  }

  protected updateRow(index: number, patch: Partial<EnvRow>): void {
    this.rows.update((rows) => rows.map((r, i) => (i === index ? { ...r, ...patch } : r)));
  }

  protected removeRow(index: number): void {
    this.rows.update((rows) => rows.filter((_, i) => i !== index));
  }

  protected toggleRemove(key: string): void {
    this.remove.update((list) => (list.includes(key) ? list.filter((k) => k !== key) : [...list, key]));
  }

  protected save(): void {
    this.saving.set(true);
    this.saveError.set(null);
    const env = Object.fromEntries(this.rows().filter((r) => r.key.trim() && r.value).map((r) => [r.key.trim(), r.value]));
    this.api.configureGateway(this.server.id, { enabled: this.enabled(), env, remove_env: this.remove() }).subscribe({
      next: (cfg) => this.ref.close(cfg),
      error: (e: unknown) => {
        this.saving.set(false);
        this.saveError.set(e);
      },
    });
  }
}
