import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { initials } from '../../core/utils/format';

@Component({
  selector: 'app-avatar',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'inline-flex shrink-0' },
  template: `
    <span
      class="relative flex items-center justify-center overflow-hidden rounded-full font-semibold text-white"
      [style.width.px]="size()"
      [style.height.px]="size()"
      [style.font-size.px]="size() * 0.38"
      style="background: var(--brand-gradient)"
    >
      @if (src() && !failed()) {
        <img [src]="src()" [alt]="name() ?? ''" class="h-full w-full object-cover" (error)="failed.set(true)" />
      } @else {
        <span aria-hidden="true">{{ letters() }}</span>
      }
    </span>
  `,
})
export class AvatarComponent {
  readonly name = input<string | null | undefined>(null);
  readonly src = input<string | null | undefined>(null);
  readonly size = input(32);
  protected readonly failed = signal(false);
  protected readonly letters = computed(() => initials(this.name()));
}
