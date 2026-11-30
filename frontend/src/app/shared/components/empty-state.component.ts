import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { IconComponent } from '../icon/icon.component';
import { IconName } from '../icon/icons';

/** Dashed placeholder for empty lists, missing pages and gated content. Project an action into it. */
@Component({
  selector: 'app-empty-state',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flex flex-col items-center justify-center rounded-xl border border-dashed border-line px-6 py-16 text-center" role="status">
      <div class="mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-surface-hover text-ink-tertiary">
        <app-icon [name]="icon()" [size]="24" />
      </div>
      <h3 class="font-semibold text-ink">{{ title() }}</h3>
      @if (description()) {
        <p class="mt-1 max-w-md text-sm text-ink-tertiary">{{ description() }}</p>
      }
      <div class="mt-5 empty:hidden"><ng-content /></div>
    </div>
  `,
})
export class EmptyStateComponent {
  readonly icon = input<IconName>('compass');
  readonly title = input.required<string>();
  readonly description = input<string | null | undefined>(null);
}
