import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { IconComponent } from '../icon/icon.component';
import { IconName } from '../icon/icons';

@Component({
  selector: 'app-stat-card',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="card h-full p-5">
      <div class="flex items-center justify-between text-sm text-ink-tertiary">
        {{ label() }}
        @if (icon(); as i) {
          <app-icon [name]="i" [size]="16" />
        }
      </div>
      <div class="mt-2 text-2xl font-semibold tracking-tight text-ink">{{ value() ?? '–' }}</div>
      @if (hint()) {
        <p class="mt-1 text-xs text-ink-tertiary">{{ hint() }}</p>
      }
    </div>
  `,
})
export class StatCardComponent {
  readonly label = input.required<string>();
  readonly value = input<string | number | null | undefined>(null);
  readonly hint = input<string | null>(null);
  readonly icon = input<IconName | null>(null);
}
