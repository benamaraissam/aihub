import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { IconComponent } from '../icon/icon.component';

@Component({
  selector: 'app-pagination',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (pages() > 1) {
      <nav class="mt-5 flex items-center justify-between gap-3 text-sm text-ink-tertiary" aria-label="Pagination">
        <span>Page {{ page() }} of {{ pages() }} · {{ total() }} results</span>
        <div class="flex gap-2">
          <button type="button" class="btn btn-outline btn-sm" [disabled]="page() <= 1" (click)="pageChange.emit(page() - 1)">
            <app-icon name="chevron-left" [size]="14" /> Previous
          </button>
          <button type="button" class="btn btn-outline btn-sm" [disabled]="page() >= pages()" (click)="pageChange.emit(page() + 1)">
            Next <app-icon name="chevron-right" [size]="14" />
          </button>
        </div>
      </nav>
    }
  `,
})
export class PaginationComponent {
  readonly page = input.required<number>();
  readonly pageSize = input.required<number>();
  readonly total = input.required<number>();
  readonly pageChange = output<number>();
  protected readonly pages = computed(() => Math.max(1, Math.ceil(this.total() / Math.max(1, this.pageSize()))));
}
