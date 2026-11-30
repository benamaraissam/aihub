import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { IconComponent } from '../icon/icon.component';
import { IconName } from '../icon/icons';

/** Compact KPI tile: icon, label, value and an optional hint on one row. */
@Component({
  selector: 'app-stat-card',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    <div class="card flex h-full items-center gap-3 px-4 py-3">
      @if (icon(); as i) {
        <span class="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-primary-50 text-primary-600 dark:bg-primary-950 dark:text-primary-300">
          <app-icon [name]="i" [size]="17" />
        </span>
      }
      <div class="min-w-0">
        <div class="truncate text-xs text-ink-tertiary">{{ label() }}</div>
        <div class="flex items-baseline gap-2">
          <span class="text-lg font-semibold tabular-nums tracking-tight text-ink">{{ value() ?? '–' }}</span>
          @if (hint()) {
            <span class="truncate text-[11px] text-ink-tertiary">{{ hint() }}</span>
          }
        </div>
      </div>
    </div>
  `,
})
export class StatCardComponent {
  readonly label = input.required<string>();
  readonly value = input<string | number | null | undefined>(null);
  readonly hint = input<string | null>(null);
  readonly icon = input<IconName | null>(null);
}
