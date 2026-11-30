import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ServerSummary } from '../../core/api/models';
import { CompactNumberPipe } from '../../core/utils/format.pipes';
import { IconComponent } from '../icon/icon.component';
import { AuthTypeBadgeComponent, RatingComponent, TransportBadgeComponent } from './catalog-badges';
import { ServerIconComponent } from './server-icon.component';

@Component({
  selector: 'app-server-card',
  imports: [RouterLink, IconComponent, AuthTypeBadgeComponent, TransportBadgeComponent, RatingComponent, ServerIconComponent, CompactNumberPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block h-full' },
  template: `
    @let s = server();
    <a [routerLink]="['/servers', s.slug]" class="group card card-hover flex h-full flex-col p-5" [attr.aria-label]="s.title + ' — ' + s.summary">
      <div class="flex items-start gap-3">
        <app-server-icon [title]="s.title" [iconUrl]="s.icon_url" />
        <div class="min-w-0 flex-1">
          <div class="flex items-center gap-1.5">
            <h3 class="truncate font-semibold text-ink group-hover:text-primary-600 dark:group-hover:text-primary-400">{{ s.title }}</h3>
            @if (s.is_verified) {
              <app-icon name="badge-check" [size]="16" svgClass="text-info-500" label="Verified publisher" />
            }
          </div>
          <p class="truncate font-mono text-[11px] text-ink-tertiary">{{ s.name }}</p>
        </div>
      </div>
      <p class="mt-3 line-clamp-2 flex-1 text-sm text-ink-secondary">{{ s.summary }}</p>
      <div class="mt-4 flex flex-wrap items-center gap-1.5">
        <app-auth-type-badge [type]="s.auth_type" />
        @if (s.latest_version; as v) {
          <app-transport-badge [transport]="v.transport" [hosted]="hosted()" />
        }
        @for (t of s.tags.slice(0, 2); track t) {
          <span class="badge badge-secondary">{{ t }}</span>
        }
      </div>
      <div class="mt-4 flex items-center justify-between border-t border-line-light pt-3 text-xs text-ink-tertiary">
        <div class="flex items-center gap-3">
          <app-rating [value]="s.rating_avg" [count]="s.rating_count" />
          <span class="inline-flex items-center gap-1"><app-icon name="download" [size]="14" /> {{ s.install_count | compactNumber }}</span>
        </div>
        <span>{{ s.latest_version ? 'v' + s.latest_version.version : '' }}</span>
      </div>
    </a>
  `,
})
export class ServerCardComponent {
  readonly server = input.required<ServerSummary>();
  protected readonly hosted = computed(() => this.server().gateway_enabled && this.server().latest_version?.transport === 'stdio');
}
