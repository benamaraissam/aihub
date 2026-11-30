import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatTabsModule } from '@angular/material/tabs';
import { Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { AuthService } from '../../core/auth/auth.service';
import { StatusBadgeComponent } from '../../shared/components/catalog-badges';
import { EmptyStateComponent } from '../../shared/components/empty-state.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { PageHeaderComponent } from '../../shared/components/page-header.component';
import { ServerCardComponent } from '../../shared/components/server-card.component';
import { SkillCardComponent } from '../../shared/components/skill-card.component';
import { StatCardComponent } from '../../shared/components/stat-card.component';
import { IconComponent } from '../../shared/icon/icon.component';
import { TokensPanelComponent } from './tokens-panel.component';

const TABS = ['servers', 'skills', 'installs', 'tokens'] as const;

@Component({
  selector: 'app-dashboard-page',
  imports: [
    RouterLink,
    MatTabsModule,
    IconComponent,
    PageHeaderComponent,
    StatCardComponent,
    StatusBadgeComponent,
    EmptyStateComponent,
    ErrorAlertComponent,
    ServerCardComponent,
    SkillCardComponent,
    TokensPanelComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './dashboard.page.html',
})
export class DashboardPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  protected readonly auth = inject(AuthService);

  readonly tab = input<string>();
  protected readonly tabIndex = computed(() => Math.max(0, TABS.indexOf((this.tab() ?? 'servers') as (typeof TABS)[number])));

  protected readonly servers = rxResource({ stream: () => this.api.myServers() });
  protected readonly skills = rxResource({ stream: () => this.api.mySkills() });
  protected readonly installs = rxResource({ stream: () => this.api.myInstalls() });

  protected readonly greeting = computed(() => `Hello, ${this.auth.displayName() ?? 'there'}`);

  protected readonly stats = computed(() => ({
    servers: this.servers.hasValue() ? this.servers.value().length : null,
    skills: this.skills.hasValue() ? this.skills.value().length : null,
    installedServers: this.installs.hasValue() ? this.installs.value().servers.length : null,
    installedSkills: this.installs.hasValue() ? this.installs.value().skills.length : null,
  }));

  protected selectTab(index: number): void {
    void this.router.navigate([], { queryParams: { tab: TABS[index] }, replaceUrl: true });
  }
}
