import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** Compact page title row used inside `.page-head`: title + one-line description on the left, actions on the right. */
@Component({
  selector: 'app-page-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    <div class="flex flex-wrap items-center justify-between gap-x-6 gap-y-3">
      <div class="min-w-0 flex-1">
        <h1 class="truncate text-xl font-semibold tracking-tight text-ink">{{ title() }}</h1>
        @if (description()) {
          <p class="mt-0.5 line-clamp-1 max-w-3xl text-sm text-ink-tertiary" [title]="description()">{{ description() }}</p>
        }
        <ng-content select="[description]" />
      </div>
      <div class="flex shrink-0 flex-wrap items-center gap-2 empty:hidden"><ng-content select="[actions]" /></div>
    </div>
  `,
})
export class PageHeaderComponent {
  readonly title = input.required<string>();
  readonly description = input<string | null>(null);
}
