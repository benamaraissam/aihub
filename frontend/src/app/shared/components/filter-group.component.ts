import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { IconComponent } from '../icon/icon.component';

/** [value, label, optional count]. An empty value means "any". */
export type FilterOption = readonly [value: string, label: string, count?: number];

/** One collapsible facet of the catalogue filter panel (single choice). */
@Component({
  selector: 'app-filter-group',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'filter-section block' },
  template: `
    <fieldset>
      <legend class="contents">
        <button
          type="button"
          class="mb-1.5 flex w-full items-center justify-between px-2 text-[11px] font-semibold uppercase tracking-wider text-ink-tertiary hover:text-ink"
          [attr.aria-expanded]="open()"
          (click)="open.set(!open())"
        >
          <span>{{ title() }}</span>
          <app-icon name="chevron-down" [size]="14" class="transition-transform" [class.-rotate-90]="!open()" />
        </button>
      </legend>
      @if (open()) {
        <ul class="space-y-px">
          @for (o of visible(); track o[0]) {
            <li>
              <button type="button" class="filter-option" [attr.aria-pressed]="value() === o[0]" (click)="valueChange.emit(o[0])">
                <span class="filter-dot" aria-hidden="true"></span>
                <span class="min-w-0 flex-1 truncate">{{ o[1] }}</span>
                @if (o[2] !== undefined) {
                  <span class="text-[11px] tabular-nums text-ink-muted">{{ o[2] }}</span>
                }
              </button>
            </li>
          }
        </ul>
        @if (options().length > limit()) {
          <button type="button" class="btn btn-link btn-sm mt-1 px-2" (click)="expanded.set(!expanded())">
            {{ expanded() ? 'Show less' : 'Show all ' + options().length }}
          </button>
        }
      }
    </fieldset>
  `,
})
export class FilterGroupComponent {
  readonly title = input.required<string>();
  readonly value = input.required<string>();
  readonly options = input.required<readonly FilterOption[]>();
  /** Options shown before "Show all". */
  readonly limit = input(8);
  readonly valueChange = output<string>();
  protected readonly open = signal(true);
  protected readonly expanded = signal(false);
  protected readonly visible = computed(() => {
    const all = this.options();
    if (this.expanded() || all.length <= this.limit()) return all;
    const head = all.slice(0, this.limit());
    const selected = all.find((o) => o[0] === this.value());
    return selected && !head.includes(selected) ? [...head, selected] : head;
  });
}
