import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../../core/api/api.service';
import { AuthService } from '../../core/auth/auth.service';
import { NotifyService } from '../../core/services/notify.service';
import { TimeAgoPipe } from '../../core/utils/format.pipes';
import { AvatarComponent } from '../../shared/components/avatar.component';
import { RatingComponent } from '../../shared/components/catalog-badges';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { IconComponent } from '../../shared/icon/icon.component';

@Component({
  selector: 'app-reviews-tab',
  imports: [FormsModule, AvatarComponent, RatingComponent, ErrorAlertComponent, IconComponent, TimeAgoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="grid gap-8 lg:grid-cols-[1fr_320px]">
      <div class="space-y-4">
        @if (reviews.error()) {
          <app-error-alert [error]="reviews.error()" [retryable]="true" (retry)="reviews.reload()" />
        } @else if (reviews.hasValue()) {
          @for (r of reviews.value(); track r.id) {
            <article class="card p-4">
              <div class="flex items-center gap-3">
                <app-avatar [name]="r.user.display_name || r.user.username" [src]="r.user.avatar_url" />
                <div class="flex-1">
                  <div class="text-sm font-medium text-ink">{{ r.user.display_name || r.user.username }}</div>
                  <div class="text-xs text-ink-tertiary">{{ r.created_at | timeAgo }}</div>
                </div>
                <app-rating [value]="r.rating" size="md" />
              </div>
              @if (r.title) {
                <h4 class="mt-3 font-medium text-ink">{{ r.title }}</h4>
              }
              @if (r.body) {
                <p class="mt-1 whitespace-pre-line text-sm text-ink-secondary">{{ r.body }}</p>
              }
            </article>
          } @empty {
            <p class="text-sm text-ink-tertiary">No reviews yet. Be the first!</p>
          }
        } @else {
          <div class="skeleton h-24"></div>
        }
      </div>
      <div class="card h-fit p-5">
        <h4 class="font-medium text-ink">Write a review</h4>
        @if (auth.isAuthenticated()) {
          <form class="mt-4 space-y-3" (ngSubmit)="submit()">
            <div class="flex gap-1" role="radiogroup" aria-label="Rating">
              @for (n of stars; track n) {
                <button type="button" role="radio" [attr.aria-checked]="n === rating()" [attr.aria-label]="n + (n === 1 ? ' star' : ' stars')" (click)="rating.set(n)">
                  <app-icon name="star" [size]="24" [svgClass]="n <= rating() ? 'fill-warning-400 text-warning-400' : 'text-ink-muted'" />
                </button>
              }
            </div>
            <label class="sr-only" for="review-title">Title</label>
            <input id="review-title" name="title" class="input-field" placeholder="Title (optional)" [ngModel]="title()" (ngModelChange)="title.set($event)" maxlength="200" />
            <label class="sr-only" for="review-body">Review</label>
            <textarea id="review-body" name="body" class="input-field" placeholder="What worked well? What could be improved?" [ngModel]="body()" (ngModelChange)="body.set($event)"></textarea>
            <app-error-alert [error]="error()" />
            <button type="submit" class="btn btn-primary w-full" [disabled]="saving()">{{ saving() ? 'Submitting…' : 'Submit review' }}</button>
          </form>
        } @else {
          <button type="button" class="btn btn-outline mt-4 w-full" (click)="auth.signIn()">Sign in to review</button>
        }
      </div>
    </div>
  `,
})
export class ReviewsTabComponent {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  protected readonly auth = inject(AuthService);
  readonly slug = input.required<string>();
  readonly reviewed = output<void>();

  protected readonly stars = [1, 2, 3, 4, 5];
  protected readonly rating = signal(5);
  protected readonly title = signal('');
  protected readonly body = signal('');
  protected readonly saving = signal(false);
  protected readonly error = signal<unknown>(null);

  protected readonly reviews = rxResource({ params: () => this.slug(), stream: ({ params }) => this.api.serverReviews(params) });

  submit(): void {
    this.saving.set(true);
    this.error.set(null);
    this.api
      .reviewServer(this.slug(), { rating: this.rating(), title: this.title().trim() || undefined, body: this.body().trim() || undefined })
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.title.set('');
          this.body.set('');
          this.notify.success('Thanks for your review');
          this.reviews.reload();
          this.reviewed.emit();
        },
        error: (e: unknown) => {
          this.saving.set(false);
          this.error.set(e);
        },
      });
  }
}
