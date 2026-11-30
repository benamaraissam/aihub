import { Clipboard } from '@angular/cdk/clipboard';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, input, signal } from '@angular/core';
import { IconComponent } from '../icon/icon.component';

@Component({
  selector: 'app-copy-button',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <button
      type="button"
      class="btn btn-ghost"
      [class.btn-icon]="!withLabel()"
      [class.btn-sm]="withLabel()"
      [class.h-7]="!withLabel()"
      [class.w-7]="!withLabel()"
      [attr.aria-label]="copied() ? 'Copied' : label()"
      [title]="label()"
      (click)="copy()"
    >
      @if (copied()) {
        <app-icon name="check" [size]="14" svgClass="text-success-600" />
      } @else {
        <app-icon name="copy" [size]="14" />
      }
      @if (withLabel()) {
        <span>{{ copied() ? 'Copied' : 'Copy' }}</span>
      }
    </button>
    <span class="sr-only" aria-live="polite">{{ copied() ? 'Copied to clipboard' : '' }}</span>
  `,
})
export class CopyButtonComponent {
  private readonly clipboard = inject(Clipboard);
  private readonly destroyRef = inject(DestroyRef);
  readonly text = input.required<string>();
  readonly label = input('Copy to clipboard');
  readonly withLabel = input(false);
  protected readonly copied = signal(false);
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    this.destroyRef.onDestroy(() => clearTimeout(this.timer));
  }

  copy(): void {
    if (this.clipboard.copy(this.text())) {
      this.copied.set(true);
      clearTimeout(this.timer);
      this.timer = setTimeout(() => this.copied.set(false), 1500);
    }
  }
}
