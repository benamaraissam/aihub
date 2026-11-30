import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SkillSummary } from '../../core/api/models';
import { CompactNumberPipe, TimeAgoPipe } from '../../core/utils/format.pipes';
import { IconComponent } from '../icon/icon.component';

@Component({
  selector: 'app-skill-card',
  imports: [RouterLink, IconComponent, CompactNumberPipe, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block h-full' },
  template: `
    @let s = skill();
    <a [routerLink]="['/skills', s.name]" class="group card card-hover flex h-full flex-col p-5">
      <div class="flex items-start justify-between gap-3">
        <div class="min-w-0">
          <h3 class="truncate font-mono text-[15px] font-semibold text-ink group-hover:text-primary-600 dark:group-hover:text-primary-400">{{ s.name }}</h3>
          <p class="text-xs text-ink-tertiary">by {{ s.owner.display_name || s.owner.username }} · {{ s.updated_at | timeAgo }}</p>
        </div>
        @if (s.latest_version; as v) {
          <span class="badge badge-outline font-mono">v{{ v.version }}</span>
        }
      </div>
      <p class="mt-3 line-clamp-3 flex-1 text-sm text-ink-secondary">{{ s.description }}</p>
      <div class="mt-4 flex flex-wrap items-center gap-1.5">
        @if (s.latest_version?.allowed_tools?.length) {
          <span class="badge badge-info"><app-icon name="lock" [size]="12" /> {{ s.latest_version?.allowed_tools?.length }} allowed tools</span>
        }
        @if (s.license) {
          <span class="badge badge-secondary">{{ s.license }}</span>
        }
        @for (t of s.tags.slice(0, 2); track t) {
          <span class="badge badge-secondary">{{ t }}</span>
        }
      </div>
      <div class="mt-4 flex items-center justify-between border-t border-line-light pt-3 text-xs text-ink-tertiary">
        <span class="inline-flex items-center gap-1"><app-icon name="download" [size]="14" /> {{ s.install_count | compactNumber }}</span>
        <span>{{ s.latest_version ? s.latest_version.files.length + ' files' : '' }}</span>
      </div>
    </a>
  `,
})
export class SkillCardComponent {
  readonly skill = input.required<SkillSummary>();
}
