import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';

/** Publisher icon, or a deterministic gradient tile with the first letter of the title. */
@Component({
  selector: 'app-server-icon',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'inline-flex shrink-0' },
  template: `
    @if (iconUrl() && !failed()) {
      <img [src]="iconUrl()" alt="" class="object-cover" [class]="sizeClass()" (error)="failed.set(true)" />
    } @else {
      <span class="flex items-center justify-center font-semibold text-white" [class]="sizeClass()" [style.background]="gradient()" aria-hidden="true">
        {{ letter() }}
      </span>
    }
  `,
})
export class ServerIconComponent {
  readonly title = input.required<string>();
  readonly iconUrl = input<string | null>(null);
  readonly large = input(false);
  readonly size = input<'sm' | 'md'>('md');
  protected readonly failed = signal(false);
  protected readonly letter = computed(() => this.title().charAt(0).toUpperCase());
  protected readonly sizeClass = computed(() =>
    this.large() ? 'h-12 w-12 rounded-xl text-xl' : this.size() === 'sm' ? 'h-8 w-8 rounded-md text-sm' : 'h-10 w-10 rounded-lg text-base',
  );
  protected readonly gradient = computed(() => {
    const hue = ((this.title().charCodeAt(0) || 0) * 37) % 360;
    return `linear-gradient(135deg, hsl(${hue} 70% 55%), hsl(${(hue + 40) % 360} 70% 45%))`;
  });
}
