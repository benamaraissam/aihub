import { ChangeDetectionStrategy, Component, input } from '@angular/core';

@Component({
  selector: 'app-page-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mb-8 flex flex-col gap-4 md:flex-row md:items-end md:justify-between">
      <div class="min-w-0">
        @if (eyebrow()) {
          <div class="eyebrow mb-2">{{ eyebrow() }}</div>
        }
        <h1 class="text-2xl font-bold tracking-tight text-ink sm:text-3xl">{{ title() }}</h1>
        @if (description()) {
          <p class="mt-2 max-w-2xl text-sm text-ink-secondary sm:text-base">{{ description() }}</p>
        }
        <ng-content select="[description]" />
      </div>
      <div class="flex shrink-0 flex-wrap items-center gap-2 empty:hidden"><ng-content select="[actions]" /></div>
    </div>
  `,
})
export class PageHeaderComponent {
  readonly title = input.required<string>();
  readonly eyebrow = input<string | null>(null);
  readonly description = input<string | null>(null);
}
