import { ChangeDetectionStrategy, Component, inject, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AppConfigService } from '../../core/config/app-config.service';
import { ThemeService } from '../../core/services/theme.service';
import { AppTitleStrategy } from '../../core/services/title.strategy';
import { IconComponent } from '../../shared/icon/icon.component';

@Component({
  selector: 'app-header',
  imports: [FormsModule, IconComponent],
  templateUrl: './app-header.component.html',
  styleUrl: './app-header.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppHeaderComponent {
  readonly toggleSidebar = output<void>();
  protected readonly theme = inject(ThemeService);
  protected readonly titles = inject(AppTitleStrategy);
  private readonly router = inject(Router);
  protected readonly query = signal('');
  private readonly config = inject(AppConfigService);

  protected docsUrl(): string {
    try {
      return this.config.url('/docs');
    } catch {
      return '/docs';
    }
  }

  search(): void {
    const q = this.query().trim();
    void this.router.navigate(['/servers'], { queryParams: q ? { q } : {} });
  }
}
