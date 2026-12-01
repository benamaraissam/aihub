import { ChangeDetectionStrategy, Component, computed, effect, input, signal } from '@angular/core';
import { IconComponent } from '../icon/icon.component';

/** Uploaded skill icon, or the default sparkles tile. */
@Component({
  selector: 'app-skill-icon',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'inline-flex shrink-0' },
  template: `
    @if (iconUrl() && !failed()) {
      <img [src]="iconUrl()" alt="" class="object-cover" [class]="box()" (error)="failed.set(true)" />
    } @else {
      <span class="flex items-center justify-center bg-gradient-to-br from-primary-500 to-violet-600 text-white" [class]="box()" aria-hidden="true">
        <app-icon name="sparkles" [size]="glyph()" />
      </span>
    }
  `,
})
export class SkillIconComponent {
  readonly iconUrl = input<string | null | undefined>(null);
  readonly size = input<'sm' | 'md' | 'lg'>('md');
  protected readonly failed = signal(false);
  protected readonly box = computed(() =>
    this.size() === 'lg' ? 'h-12 w-12 rounded-xl' : this.size() === 'sm' ? 'h-8 w-8 rounded-md' : 'h-10 w-10 rounded-lg',
  );
  protected readonly glyph = computed(() => (this.size() === 'lg' ? 22 : this.size() === 'sm' ? 15 : 18));

  constructor() {
    effect(() => {
      this.iconUrl();
      this.failed.set(false);
    });
  }
}
