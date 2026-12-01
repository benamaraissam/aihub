import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { TitleCasePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MatDialog } from '@angular/material/dialog';
import { MatTabsModule } from '@angular/material/tabs';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { ApiService } from '../../core/api/api.service';
import { GatewayConfig, ModerationInput, PublicationStatus, ServerSummary, SkillSummary } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { ShortDatePipe, TimeAgoPipe } from '../../core/utils/format.pipes';
import { AvatarComponent } from '../../shared/components/avatar.component';
import { AuthTypeBadgeComponent, StatusBadgeComponent } from '../../shared/components/catalog-badges';
import { EmptyStateComponent } from '../../shared/components/empty-state.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { PageHeaderComponent } from '../../shared/components/page-header.component';
import { StatCardComponent } from '../../shared/components/stat-card.component';
import { IconComponent } from '../../shared/icon/icon.component';
import { GatewayDialogComponent, GatewayDialogData } from './gateway-dialog.component';
import { OAuthClientsPanelComponent } from './oauth-clients-panel.component';
import { TeamsPanelComponent } from './teams-panel.component';

type Kind = 'server' | 'skill';

function describe(body: ModerationInput): string {
  if (body.is_featured != null) return body.is_featured ? 'featured' : 'unfeatured';
  if (body.is_verified != null) return body.is_verified ? 'verified' : 'unverified';
  return body.status;
}

@Component({
  selector: 'app-admin-page',
  imports: [
    TeamsPanelComponent,
    OAuthClientsPanelComponent,
    FormsModule,
    RouterLink,
    MatTabsModule,
    IconComponent,
    PageHeaderComponent,
    StatCardComponent,
    StatusBadgeComponent,
    AuthTypeBadgeComponent,
    AvatarComponent,
    EmptyStateComponent,
    ErrorAlertComponent,
    ShortDatePipe,
    TimeAgoPipe,
    TitleCasePipe,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './admin.page.html',
})
export class AdminPage {
  private readonly api = inject(ApiService);
  private readonly dialog = inject(MatDialog);
  private readonly notify = inject(NotifyService);

  protected readonly statuses: PublicationStatus[] = ['pending', 'approved', 'rejected', 'archived'];
  protected readonly status = signal<PublicationStatus>('pending');
  protected readonly notes = signal<Partial<Record<string, string>>>({});
  protected readonly busy = signal<string | null>(null);

  protected readonly stats = rxResource({ stream: () => this.api.adminStats() });
  protected readonly queue = rxResource({ params: () => this.status(), stream: ({ params }) => this.api.adminQueue(params) });
  protected readonly users = rxResource({ stream: () => this.api.adminUsers() });

  protected setNote(id: string, note: string): void {
    this.notes.update((n) => ({ ...n, [id]: note }));
  }

  protected moderate(kind: Kind, item: ServerSummary | SkillSummary, body: ModerationInput): void {
    const payload: ModerationInput = { ...body, note: this.notes()[item.id]?.trim() || null };
    const request: Observable<unknown> = kind === 'server' ? this.api.moderateServer(item.id, payload) : this.api.moderateSkill(item.id, payload);
    this.busy.set(item.id);
    request.subscribe({
      next: () => {
        this.busy.set(null);
        this.notify.success(`${kind === 'server' ? 'Server' : 'Skill'} ${describe(body)}`);
        this.queue.reload();
        this.stats.reload();
      },
      error: (e: unknown) => {
        this.busy.set(null);
        this.notify.error(e instanceof Error ? e.message : 'Moderation failed');
      },
    });
  }

  protected openGateway(server: ServerSummary): void {
    this.dialog
      .open<GatewayDialogComponent, GatewayDialogData, GatewayConfig>(GatewayDialogComponent, { data: { server }, width: '640px', maxWidth: '95vw' })
      .afterClosed()
      .subscribe((cfg) => {
        if (cfg) {
          this.notify.success(cfg.enabled ? 'Gateway enabled — the server will start on first request' : 'Gateway disabled');
          this.queue.reload();
        }
      });
  }

  protected versionSource(s: ServerSummary): string {
    const v = s.latest_version;
    return v ? `v${v.version} · ${v.registry_type}: ${v.package_identifier ?? v.remote_url ?? ''}` : 'no version';
  }
}
