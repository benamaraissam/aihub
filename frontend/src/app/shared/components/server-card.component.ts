import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ServerSummary } from '../../core/api/models';
import { CompactNumberPipe } from '../../core/utils/format.pipes';
import { IconComponent } from '../icon/icon.component';
import { AuthTypeBadgeComponent, RatingComponent, TransportBadgeComponent } from './catalog-badges';
import { ServerIconComponent } from './server-icon.component';

/** Server tile (grid) or dense row (list). Every block has a fixed height so tiles line up across the grid. */
@Component({
  selector: 'app-server-card',
  imports: [RouterLink, IconComponent, AuthTypeBadgeComponent, TransportBadgeComponent, RatingComponent, ServerIconComponent, CompactNumberPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block h-full' },
  template: `
    @let s = server();
    @if (variant() === 'row') {
      <a [routerLink]="['/servers', s.slug]" class="group data-row" [attr.aria-label]="s.title + ' — ' + s.summary">
        <app-server-icon [title]="s.title" [iconUrl]="s.icon_url" size="sm" />
        <div class="min-w-0 flex-1 sm:w-56 sm:flex-none">
          <div class="flex items-center gap-1">
            <span class="truncate text-sm font-semibold text-ink group-hover:text-primary-600 dark:group-hover:text-primary-400">{{ s.title }}</span>
            @if (s.is_verified) {
              <app-icon name="badge-check" [size]="14" svgClass="text-info-500" label="Verified publisher" />
            }
            @if (s.visibility === 'private') {
              <app-icon name="lock" [size]="12" svgClass="text-ink-tertiary" label="Private" />
            }
          </div>
          <p class="truncate font-mono text-[11px] text-ink-tertiary">{{ s.name }}</p>
        </div>
        <p class="hidden min-w-0 flex-1 truncate text-sm text-ink-secondary xl:block">{{ s.summary }}</p>
        <div class="hidden w-52 shrink-0 items-center justify-end gap-1.5 lg:flex">
          <app-auth-type-badge [type]="s.auth_type" />
          @if (s.latest_version; as v) {
            <app-transport-badge [transport]="v.transport" [hosted]="hosted()" [compact]="true" />
          }
        </div>
        <div class="hidden w-32 shrink-0 items-center justify-end gap-3 text-xs text-ink-tertiary sm:flex">
          <app-rating [value]="s.rating_avg" />
          <span class="inline-flex items-center gap-1 tabular-nums"><app-icon name="download" [size]="13" /> {{ s.install_count | compactNumber }}</span>
        </div>
        <app-icon name="chevron-right" [size]="16" class="shrink-0 text-ink-muted group-hover:text-ink" />
      </a>
    } @else {
      <a [routerLink]="['/servers', s.slug]" class="group card card-hover flex h-full flex-col p-4" [attr.aria-label]="s.title + ' — ' + s.summary">
        <div class="flex items-start gap-3">
          <app-server-icon [title]="s.title" [iconUrl]="s.icon_url" />
          <div class="min-w-0 flex-1">
            <div class="flex items-center gap-1">
              <h3 class="truncate text-[15px] font-semibold leading-5 text-ink group-hover:text-primary-600 dark:group-hover:text-primary-400">{{ s.title }}</h3>
              @if (s.is_verified) {
                <app-icon name="badge-check" [size]="15" svgClass="text-info-500" label="Verified publisher" />
              }
            @if (s.visibility === 'private') {
              <app-icon name="lock" [size]="13" svgClass="text-ink-tertiary" label="Private" />
            }
            </div>
            <p class="mt-0.5 truncate font-mono text-[11px] leading-4 text-ink-tertiary">{{ s.name }}</p>
          </div>
          @if (s.latest_version; as v) {
            <span class="shrink-0 font-mono text-[11px] leading-5 text-ink-muted">v{{ v.version }}</span>
          }
        </div>
        <p class="mt-3 line-clamp-2 h-10 text-[13px] leading-5 text-ink-secondary">{{ s.summary }}</p>
        <div class="mt-3 flex h-6 items-center gap-1.5 overflow-hidden">
          <app-auth-type-badge [type]="s.auth_type" />
          @if (s.latest_version; as v) {
            <app-transport-badge [transport]="v.transport" [hosted]="hosted()" [compact]="true" />
          }
        </div>
        <div class="min-h-3 flex-1" aria-hidden="true"></div>
        <div class="flex items-center justify-between gap-2 border-t border-line-light pt-3 text-xs text-ink-tertiary">
          <div class="flex items-center gap-3">
            <app-rating [value]="s.rating_avg" [count]="s.rating_count" />
            <span class="inline-flex items-center gap-1 tabular-nums"><app-icon name="download" [size]="13" /> {{ s.install_count | compactNumber }}</span>
          </div>
          @if (s.tags[0]; as tag) {
            <span class="truncate">#{{ tag }}</span>
          }
        </div>
      </a>
    }
  `,
})
export class ServerCardComponent {
  readonly server = input.required<ServerSummary>();
  readonly variant = input<'card' | 'row'>('card');
  protected readonly hosted = computed(() => this.server().gateway_enabled && this.server().latest_version?.transport === 'stdio');
}
