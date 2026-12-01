import { ChangeDetectionStrategy, Component, input, model } from '@angular/core';
import { Visibility } from '../../core/api/models';
import { IconComponent } from '../icon/icon.component';

/** Public / private choice shown when publishing or managing a server or skill. */
@Component({
  selector: 'app-visibility-picker',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="grid gap-2" [class.sm:grid-cols-2]="!stacked()" role="radiogroup" aria-label="Visibility">
      @for (option of options; track option.value) {
        <button
          type="button"
          role="radio"
          class="card flex items-start gap-3 p-3 text-left transition-colors"
          [class.ring-2]="value() === option.value"
          [class.ring-primary-500]="value() === option.value"
          [attr.aria-checked]="value() === option.value"
          [attr.data-testid]="'visibility-' + option.value"
          [disabled]="disabled()"
          (click)="value.set(option.value)"
        >
          <span class="mt-0.5 flex h-7 w-7 shrink-0 items-center justify-center rounded-md bg-surface-hover text-ink-secondary">
            <app-icon [name]="option.icon" [size]="15" />
          </span>
          <span class="min-w-0">
            <span class="block text-sm font-medium text-ink">{{ option.label }}</span>
            <span class="block text-xs text-ink-tertiary">{{ option.hint }}</span>
          </span>
        </button>
      }
    </div>
  `,
})
export class VisibilityPickerComponent {
  readonly value = model<Visibility>('public');
  readonly disabled = input(false);
  /** One option per row (narrow side panels). */
  readonly stacked = input(false);

  protected readonly options = [
    { value: 'public' as const, icon: 'globe' as const, label: 'Public', hint: 'Listed in the catalogue for everyone once approved.' },
    { value: 'private' as const, icon: 'lock' as const, label: 'Private', hint: 'Only you, the people and teams you share with, and admins.' },
  ];
}
