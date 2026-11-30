import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '../../shared/components/empty-state.component';

@Component({
  selector: 'app-forbidden-page',
  imports: [EmptyStateComponent, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page-body flex items-center justify-center">
      <div class="w-full max-w-lg">
    <app-empty-state icon="shield-alert" title="Administrator role required" description="Your account does not carry an admin role claim.">
      <a routerLink="/" class="btn btn-outline">Go home</a>
    </app-empty-state>
      </div>
    </div>
  `,
})
export class ForbiddenPage {}
