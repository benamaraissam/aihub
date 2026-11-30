import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { EmptyStateComponent } from '../../shared/components/empty-state.component';

@Component({
  selector: 'app-not-found-page',
  imports: [EmptyStateComponent, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="page-body flex items-center justify-center">
      <div class="w-full max-w-lg">
    <app-empty-state icon="compass" title="Page not found" description="The page you are looking for does not exist or has been moved.">
      <a routerLink="/" class="btn btn-gradient">Go home</a>
    </app-empty-state>
      </div>
    </div>
  `,
})
export class NotFoundPage {}
