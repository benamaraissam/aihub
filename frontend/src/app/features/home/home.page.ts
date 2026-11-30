import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { AuthService } from '../../core/auth/auth.service';
import { CardGridSkeletonComponent } from '../../shared/components/card-grid-skeleton.component';
import { EmptyStateComponent } from '../../shared/components/empty-state.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { ServerCardComponent } from '../../shared/components/server-card.component';
import { SkillCardComponent } from '../../shared/components/skill-card.component';
import { IconComponent } from '../../shared/icon/icon.component';
import { IconName } from '../../shared/icon/icons';

const CATEGORY_ICONS: Record<string, IconName> = {
  code: 'code-xml',
  database: 'database',
  calendar: 'calendar',
  'message-square': 'message-square',
  cloud: 'cloud',
  sparkles: 'sparkles',
  wallet: 'wallet',
  shield: 'shield',
};

@Component({
  selector: 'app-home-page',
  imports: [
    FormsModule,
    RouterLink,
    IconComponent,
    CardGridSkeletonComponent,
    ServerCardComponent,
    SkillCardComponent,
    ErrorAlertComponent,
    EmptyStateComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './home.page.html',
})
export class HomePage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  protected readonly auth = inject(AuthService);

  protected readonly query = signal('');
  protected readonly popular = ['github', 'postgres', 'slack', 'pdf', 'azure'];

  protected readonly servers = rxResource({ stream: () => this.api.featuredServers() });
  protected readonly skills = rxResource({ stream: () => this.api.featuredSkills() });
  protected readonly categories = rxResource({ stream: () => this.api.categories() });

  protected readonly providerLabel = computed(() => {
    const providers = this.auth.providers().filter((p) => p.type !== 'dev');
    if (providers.length) return `Sign in with ${providers.map((p) => p.display_name).join(' or ')}`;
    return this.auth.providers().length ? 'Development identity provider' : 'OAuth 2.0 / OIDC';
  });

  protected readonly features = [
    {
      title: 'Generic OAuth 2.0 / OIDC',
      body: 'Bring Duende IdentityServer, Microsoft Entra ID, Keycloak, Auth0 or any provider with a discovery document. PKCE in the browser, JWKS validation on the API.',
    },
    {
      title: 'Agent Skills, first class',
      body: 'Publish SKILL.md based skills with scripts and references. Validated against the Agent Skills format, versioned, downloadable and served over MCP.',
    },
    {
      title: 'Store as an MCP server',
      body: 'Agents connect to /mcp with the same bearer tokens to search the catalogue and load skills on demand. RFC 9728 metadata included.',
    },
  ];

  protected categoryIcon(icon: string | null): IconName {
    return CATEGORY_ICONS[icon ?? ''] ?? 'boxes';
  }

  protected search(): void {
    const q = this.query().trim();
    void this.router.navigate(['/servers'], { queryParams: q ? { q } : {} });
  }
}
