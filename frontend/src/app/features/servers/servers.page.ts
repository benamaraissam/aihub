import { ChangeDetectionStrategy, Component, computed, effect, inject, input, linkedSignal, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { AuthType, Page, ServerListParams, ServerSort, ServerSummary, TransportType } from '../../core/api/models';
import { mergeQuery, QueryPatch, toPage } from '../../core/utils/query-params';
import { viewModeSignal } from '../../core/utils/view-mode';
import { CardGridSkeletonComponent } from '../../shared/components/card-grid-skeleton.component';
import { EmptyStateComponent } from '../../shared/components/empty-state.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { FilterGroupComponent, FilterOption } from '../../shared/components/filter-group.component';
import { PageHeaderComponent } from '../../shared/components/page-header.component';
import { PaginationComponent } from '../../shared/components/pagination.component';
import { ServerCardComponent } from '../../shared/components/server-card.component';
import { IconComponent } from '../../shared/icon/icon.component';

export const SERVER_PAGE_SIZE = 24;

const AUTH_OPTIONS: readonly FilterOption[] = [
  ['', 'Any'],
  ['none', 'No auth'],
  ['oauth2', 'OAuth 2.0'],
  ['api_key', 'API key'],
];

const TRANSPORT_OPTIONS: readonly FilterOption[] = [
  ['', 'Any'],
  ['stdio', 'stdio (local)'],
  ['streamable-http', 'Streamable HTTP'],
  ['sse', 'SSE (legacy)'],
];

/** Server catalogue: filters, search, sort and pagination are all kept in the URL query string. */
@Component({
  selector: 'app-servers-page',
  imports: [
    FormsModule,
    RouterLink,
    IconComponent,
    PageHeaderComponent,
    FilterGroupComponent,
    CardGridSkeletonComponent,
    ServerCardComponent,
    EmptyStateComponent,
    ErrorAlertComponent,
    PaginationComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './servers.page.html',
})
export class ServersPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);

  // Bound from the query string (withComponentInputBinding).
  readonly q = input<string>();
  readonly category = input<string>();
  readonly tag = input<string>();
  readonly auth = input<string>();
  readonly transport = input<string>();
  readonly sort = input<string>();
  readonly page = input<string>();

  protected readonly authOptions = AUTH_OPTIONS;
  protected readonly transportOptions = TRANSPORT_OPTIONS;
  protected readonly search = signal('');
  protected readonly filtersOpen = signal(false);
  protected readonly view = viewModeSignal('servers');

  protected readonly params = computed<ServerListParams>(() => ({
    q: this.q() ?? '',
    category: this.category() ?? '',
    tag: this.tag() ?? '',
    auth: (this.auth() ?? '') as AuthType | '',
    transport: (this.transport() ?? '') as TransportType | '',
    sort: (this.sort() || 'popular') as ServerSort,
    page: toPage(this.page()),
    page_size: SERVER_PAGE_SIZE,
  }));

  protected readonly servers = rxResource({ params: () => this.params(), stream: ({ params }) => this.api.listServers(params) });
  /** Last loaded page, kept while the next one loads (no skeleton flash when filters change). */
  protected readonly lastPage = linkedSignal<Page<ServerSummary> | undefined, Page<ServerSummary> | undefined>({
    source: () => (this.servers.hasValue() ? this.servers.value() : undefined),
    computation: (value, previous) => value ?? (this.servers.error() ? undefined : previous?.value),
  });
  protected readonly categories = rxResource({ stream: () => this.api.categories() });
  protected readonly tags = rxResource({ stream: () => this.api.tags() });

  protected readonly categoryOptions = computed<FilterOption[]>(() => [
    ['', 'All categories'],
    ...(this.categories.hasValue() ? this.categories.value().map((c): FilterOption => [c.slug, c.name, c.server_count]) : []),
  ]);

  protected readonly topTags = computed(() => (this.tags.hasValue() ? this.tags.value().slice(0, 24) : []));

  protected readonly activeFilters = computed(() => {
    const p = this.params();
    return (
      [
        ['category', p.category],
        ['tag', p.tag],
        ['auth', p.auth],
        ['transport', p.transport],
      ] as const
    ).filter(([, v]) => !!v);
  });

  constructor() {
    effect(() => this.search.set(this.q() ?? ''));
  }

  protected set(patch: QueryPatch): void {
    const p = this.params();
    const current: QueryPatch = { q: p.q, category: p.category, tag: p.tag, auth: p.auth, transport: p.transport, sort: this.sort(), page: p.page };
    void this.router.navigate([], { queryParams: mergeQuery(current, patch) });
  }

  protected submitSearch(): void {
    this.set({ q: this.search().trim() });
  }

  protected removeFilter(key: string): void {
    this.set({ [key]: '' });
  }

  protected toggleTag(tag: string): void {
    this.set({ tag: this.params().tag === tag ? '' : tag });
  }

  protected clearAll(): void {
    void this.router.navigate([], { queryParams: {} });
  }
}
