import { ChangeDetectionStrategy, Component, input } from '@angular/core';

@Component({
  selector: 'app-spinner',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'inline-flex', role: 'status' },
  template: `
    <span
      class="animate-spin rounded-full border-2 border-primary-500 border-t-transparent"
      [style.width.px]="size()"
      [style.height.px]="size()"
    ></span>
    <span class="sr-only">{{ label() }}</span>
  `,
})
export class SpinnerComponent {
  readonly size = input(20);
  readonly label = input('Loading…');
}
