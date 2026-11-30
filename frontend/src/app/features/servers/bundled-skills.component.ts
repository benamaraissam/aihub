import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { ApiService } from '../../core/api/api.service';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { SkillCardComponent } from '../../shared/components/skill-card.component';

@Component({
  selector: 'app-bundled-skills',
  imports: [SkillCardComponent, ErrorAlertComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (skills.error()) {
      <app-error-alert [error]="skills.error()" [retryable]="true" (retry)="skills.reload()" />
    } @else if (skills.hasValue()) {
      @if (skills.value().length) {
        <p class="mb-4 text-sm text-ink-tertiary">Skills the publisher recommends loading alongside this server.</p>
        <div class="grid gap-4 sm:grid-cols-2">
          @for (s of skills.value(); track s.id) {
            <app-skill-card [skill]="s" />
          }
        </div>
      } @else {
        <p class="text-sm text-ink-tertiary">No published skills are bundled with this server.</p>
      }
    } @else {
      <div class="skeleton h-40"></div>
    }
  `,
})
export class BundledSkillsComponent {
  private readonly api = inject(ApiService);
  readonly slug = input.required<string>();
  protected readonly skills = rxResource({ params: () => this.slug(), stream: ({ params }) => this.api.serverSkills(params) });
}
