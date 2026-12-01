import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SkillSummary } from '../../core/api/models';
import { CompactNumberPipe, TimeAgoPipe } from '../../core/utils/format.pipes';
import { IconComponent } from '../icon/icon.component';

/** Skill tile (grid) or dense row (list), same rhythm as the server card. */
@Component({
  selector: 'app-skill-card',
  imports: [RouterLink, IconComponent, CompactNumberPipe, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block h-full' },
  template: `
    @let s = skill();
    @if (variant() === 'row') {
      <a [routerLink]="['/skills', s.name]" class="group data-row">
        <span class="flex h-8 w-8 shrink-0 items-center justify-center rounded-md bg-gradient-to-br from-primary-500 to-violet-600 text-white" aria-hidden="true">
          <app-icon name="sparkles" [size]="15" />
        </span>
        <div class="min-w-0 flex-1 sm:w-56 sm:flex-none">
          <span class="flex items-center gap-1"><span class="truncate font-mono text-sm font-semibold text-ink group-hover:text-primary-600 dark:group-hover:text-primary-400">{{ s.name }}</span>@if (s.visibility === 'private') {<app-icon name="lock" [size]="12" svgClass="text-ink-tertiary" label="Private" />}</span>
          <p class="truncate text-[11px] text-ink-tertiary">{{ s.owner.display_name || s.owner.username }} · {{ s.updated_at | timeAgo }}</p>
        </div>
        <p class="hidden min-w-0 flex-1 truncate text-sm text-ink-secondary xl:block">{{ s.description }}</p>
        <div class="hidden w-40 shrink-0 items-center justify-end gap-1.5 lg:flex">
          @if (s.latest_version?.allowed_tools?.length) {
            <span class="badge badge-info"><app-icon name="lock" [size]="12" /> {{ s.latest_version?.allowed_tools?.length }} tools</span>
          }
          @if (s.license) {
            <span class="badge badge-secondary">{{ s.license }}</span>
          }
        </div>
        <div class="hidden w-32 shrink-0 items-center justify-end gap-3 text-xs text-ink-tertiary sm:flex">
          <span class="font-mono">{{ s.latest_version ? 'v' + s.latest_version.version : '' }}</span>
          <span class="inline-flex items-center gap-1 tabular-nums"><app-icon name="download" [size]="13" /> {{ s.install_count | compactNumber }}</span>
        </div>
        <app-icon name="chevron-right" [size]="16" class="shrink-0 text-ink-muted group-hover:text-ink" />
      </a>
    } @else {
      <a [routerLink]="['/skills', s.name]" class="group card card-hover flex h-full flex-col p-4">
        <div class="flex items-start gap-3">
          <span class="flex h-10 w-10 shrink-0 items-center justify-center rounded-lg bg-gradient-to-br from-primary-500 to-violet-600 text-white" aria-hidden="true">
            <app-icon name="sparkles" [size]="18" />
          </span>
          <div class="min-w-0 flex-1">
            <div class="flex items-center gap-1"><h3 class="truncate font-mono text-[14px] font-semibold leading-5 text-ink group-hover:text-primary-600 dark:group-hover:text-primary-400">{{ s.name }}</h3>@if (s.visibility === 'private') {<app-icon name="lock" [size]="13" svgClass="text-ink-tertiary" label="Private" />}</div>
            <p class="mt-0.5 truncate text-[11px] leading-4 text-ink-tertiary">{{ s.owner.display_name || s.owner.username }} · {{ s.updated_at | timeAgo }}</p>
          </div>
          @if (s.latest_version; as v) {
            <span class="shrink-0 font-mono text-[11px] leading-5 text-ink-muted">v{{ v.version }}</span>
          }
        </div>
        <p class="mt-3 line-clamp-2 h-10 text-[13px] leading-5 text-ink-secondary">{{ s.description }}</p>
        <div class="mt-3 flex h-6 items-center gap-1.5 overflow-hidden">
          @if (s.latest_version?.allowed_tools?.length) {
            <span class="badge badge-info"><app-icon name="lock" [size]="12" /> {{ s.latest_version?.allowed_tools?.length }} allowed tools</span>
          }
          @if (s.license) {
            <span class="badge badge-secondary">{{ s.license }}</span>
          }
        </div>
        <div class="min-h-3 flex-1" aria-hidden="true"></div>
        <div class="flex items-center justify-between gap-2 border-t border-line-light pt-3 text-xs text-ink-tertiary">
          <div class="flex items-center gap-3">
            <span class="inline-flex items-center gap-1 tabular-nums"><app-icon name="download" [size]="13" /> {{ s.install_count | compactNumber }}</span>
            <span class="inline-flex items-center gap-1"><app-icon name="file-text" [size]="13" /> {{ s.latest_version?.files?.length ?? 0 }} files</span>
          </div>
          @if (s.tags[0]; as tag) {
            <span class="truncate">#{{ tag }}</span>
          }
        </div>
      </a>
    }
  `,
})
export class SkillCardComponent {
  readonly skill = input.required<SkillSummary>();
  readonly variant = input<'card' | 'row'>('card');
}
