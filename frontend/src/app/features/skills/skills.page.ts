import { ChangeDetectionStrategy, Component, computed, effect, inject, input, linkedSignal, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { Page, SkillListParams, SkillSort, SkillSummary } from '../../core/api/models';
import { mergeQuery, QueryPatch, toPage } from '../../core/utils/query-params';
import { viewModeSignal } from '../../core/utils/view-mode';
import { CardGridSkeletonComponent } from '../../shared/components/card-grid-skeleton.component';
import { EmptyStateComponent } from '../../shared/components/empty-state.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { FilterGroupComponent, FilterOption } from '../../shared/components/filter-group.component';
import { PageHeaderComponent } from '../../shared/components/page-header.component';
import { PaginationComponent } from '../../shared/components/pagination.component';
import { SkillCardComponent } from '../../shared/components/skill-card.component';
import { IconComponent } from '../../shared/icon/icon.component';

@Component({
  selector: 'app-skills-page',
  imports: [
    FormsModule,
    RouterLink,
    IconComponent,
    PageHeaderComponent,
    FilterGroupComponent,
    CardGridSkeletonComponent,
    SkillCardComponent,
    EmptyStateComponent,
    ErrorAlertComponent,
    PaginationComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './skills.page.html',
})
export class SkillsPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);

  readonly q = input<string>();
  readonly category = input<string>();
  readonly tag = input<string>();
  readonly sort = input<string>();
  readonly page = input<string>();

  protected readonly search = signal('');
  protected readonly filtersOpen = signal(false);
  protected readonly view = viewModeSignal('skills');

  protected readonly params = computed<SkillListParams>(() => ({
    q: this.q() ?? '',
    category: this.category() ?? '',
    tag: this.tag() ?? '',
    sort: (this.sort() || 'popular') as SkillSort,
    page: toPage(this.page()),
    page_size: 24,
  }));

  protected readonly skills = rxResource({ params: () => this.params(), stream: ({ params }) => this.api.listSkills(params) });
  protected readonly lastPage = linkedSignal<Page<SkillSummary> | undefined, Page<SkillSummary> | undefined>({
    source: () => (this.skills.hasValue() ? this.skills.value() : undefined),
    computation: (value, previous) => value ?? (this.skills.error() ? undefined : previous?.value),
  });
  protected readonly categories = rxResource({ stream: () => this.api.categories() });

  protected readonly categoryOptions = computed<FilterOption[]>(() => [
    ['', 'All categories'],
    ...(this.categories.hasValue() ? this.categories.value().map((c): FilterOption => [c.slug, c.name, c.skill_count]) : []),
  ]);

  constructor() {
    effect(() => this.search.set(this.q() ?? ''));
  }

  protected set(patch: QueryPatch): void {
    const p = this.params();
    void this.router.navigate([], { queryParams: mergeQuery({ q: p.q, category: p.category, tag: p.tag, sort: this.sort(), page: p.page }, patch) });
  }

  protected submitSearch(): void {
    this.set({ q: this.search().trim() });
  }

  protected clearAll(): void {
    void this.router.navigate([], { queryParams: {} });
  }
}
