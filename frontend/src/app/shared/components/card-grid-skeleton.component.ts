import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

@Component({
  selector: 'app-card-grid-skeleton',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (variant() === 'row') {
      <div class="card divide-line overflow-hidden" aria-busy="true" aria-label="Loading">
        @for (i of items(); track i) {
          <div class="flex items-center gap-4 px-4 py-3"><div class="skeleton h-8 w-8"></div><div class="skeleton h-4 flex-1"></div></div>
        }
      </div>
    } @else {
      <div class="catalog-grid" aria-busy="true" aria-label="Loading">
        @for (i of items(); track i) {
          <div class="skeleton h-[182px] rounded-xl border border-line-light"></div>
        }
      </div>
    }
  `,
})
export class CardGridSkeletonComponent {
  readonly count = input(6);
  readonly variant = input<'card' | 'row'>('card');
  protected readonly items = computed(() => Array.from({ length: this.count() }, (_, i) => i));
}
