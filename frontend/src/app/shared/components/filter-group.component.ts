import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

export type FilterOption = readonly [value: string, label: string];

@Component({
  selector: 'app-filter-group',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <fieldset class="mb-5">
      <legend class="mb-1.5 text-sm font-medium text-ink">{{ title() }}</legend>
      <ul class="space-y-0.5">
        @for (o of options(); track o[0]) {
          <li>
            <button
              type="button"
              class="w-full rounded-md px-2 py-1 text-left text-sm transition-colors hover:bg-surface-hover hover:text-ink"
              [class.is-active]="value() === o[0]"
              [class.text-ink-secondary]="value() !== o[0]"
              [attr.aria-pressed]="value() === o[0]"
              (click)="valueChange.emit(o[0])"
            >
              {{ o[1] }}
            </button>
          </li>
        }
      </ul>
    </fieldset>
  `,
})
export class FilterGroupComponent {
  readonly title = input.required<string>();
  readonly value = input.required<string>();
  readonly options = input.required<readonly FilterOption[]>();
  readonly valueChange = output<string>();
}
