import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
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
  layers: 'layers',
  'flask-conical': 'flask-conical',
  activity: 'activity',
  'book-open': 'book-open',
  kanban: 'kanban',
  plug: 'plug',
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

  protected readonly query = signal('');
  protected readonly servers = rxResource({ stream: () => this.api.featuredServers() });
  protected readonly skills = rxResource({ stream: () => this.api.featuredSkills() });
  protected readonly categories = rxResource({ stream: () => this.api.categories() });
  private readonly tags = rxResource({ stream: () => this.api.tags() });
  /** The most used tags of the catalogue (nothing on an empty store). */
  protected readonly popular = computed(() =>
    (this.tags.hasValue() ? this.tags.value() : [])
      .slice()
      .sort((a, b) => b.count - a.count)
      .slice(0, 5)
      .map((t) => t.tag),
  );



  protected categoryIcon(icon: string | null): IconName {
    return CATEGORY_ICONS[icon ?? ''] ?? 'boxes';
  }

  protected search(): void {
    const q = this.query().trim();
    void this.router.navigate(['/servers'], { queryParams: q ? { q } : {} });
  }
}
