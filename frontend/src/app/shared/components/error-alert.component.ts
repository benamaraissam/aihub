import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { ApiError } from '../../core/api/api-error';
import { IconComponent } from '../icon/icon.component';

/** Inline error box: shows the problem `detail` and any field `errors` returned by the API. */
@Component({
  selector: 'app-error-alert',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (message()) {
      <div class="alert alert-error" role="alert">
        <app-icon name="circle-alert" [size]="16" svgClass="mt-0.5" />
        <div class="min-w-0 flex-1">
          @if (heading()) {
            <p class="font-medium">{{ heading() }}</p>
          }
          <p class="break-words">{{ message() }}</p>
          @if (details().length) {
            <ul class="mt-1 list-disc space-y-0.5 pl-4 text-xs">
              @for (d of details(); track d) {
                <li>{{ d }}</li>
              }
            </ul>
          }
          @if (retryable()) {
            <button type="button" class="btn btn-outline btn-sm mt-3" (click)="retry.emit()">
              <app-icon name="refresh-cw" [size]="14" /> Try again
            </button>
          }
        </div>
      </div>
    }
  `,
})
export class ErrorAlertComponent {
  readonly error = input<unknown>(null);
  readonly heading = input<string | null>(null);
  readonly retryable = input(false);
  readonly retry = output<void>();

  protected readonly message = computed(() => {
    const e = this.error();
    if (!e) return null;
    if (typeof e === 'string') return e;
    return e instanceof Error ? e.message : 'Something went wrong';
  });

  protected readonly details = computed(() => {
    const e = this.error();
    if (!(e instanceof ApiError)) return [];
    // Field messages already folded into `message` when there is no detail.
    // Problem responses often repeat `detail` as a field error: don't show it twice.
    const detail = e.detail;
    return detail ? e.fieldMessages.filter((m) => m !== detail && !m.endsWith(`: ${detail}`)) : [];
  });
}
