import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { initials } from '../../core/utils/format';
import { IconComponent } from '../../shared/icon/icon.component';
import { IconName } from '../../shared/icon/icons';

interface NavItem {
  label: string;
  icon: IconName;
  link: string;
  queryParams?: Record<string, string>;
  exact?: boolean;
}

interface NavSection {
  title: string;
  items: NavItem[];
}

@Component({
  selector: 'app-sidebar',
  imports: [RouterLink, RouterLinkActive, IconComponent],
  templateUrl: './app-sidebar.component.html',
  styleUrl: './app-sidebar.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppSidebarComponent {
  readonly isCollapsed = input(false);
  readonly mobileOpen = input(false);
  readonly collapseToggled = output<void>();
  readonly mobileDrawerClose = output<void>();

  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  /** Labels are shown when expanded, or when the mobile drawer is open. */
  protected readonly expanded = computed(() => !this.isCollapsed() || this.mobileOpen());
  protected readonly isDevIdp = computed(() => this.auth.config()?.mode === 'dev');
  protected readonly userInitials = computed(() => initials(this.auth.displayName()));

  protected readonly sections = computed<NavSection[]>(() => {
    const sections: NavSection[] = [
      {
        title: 'Discover',
        items: [
          { label: 'Home', icon: 'house', link: '/', exact: true },
          { label: 'Servers', icon: 'boxes', link: '/servers' },
          { label: 'Skills', icon: 'sparkles', link: '/skills' },
          { label: 'Connect', icon: 'plug', link: '/connect' },
        ],
      },
    ];
    if (this.auth.isAuthenticated()) {
      sections.push(
        {
          title: 'Publish',
          items: [
            { label: 'MCP server', icon: 'server', link: '/publish/server' },
            { label: 'Agent skill', icon: 'upload', link: '/publish/skill' },
          ],
        },
        {
          title: 'Workspace',
          items: [
            { label: 'Dashboard', icon: 'layout-dashboard', link: '/dashboard' },
            ...(this.auth.isAdmin() ? [{ label: 'Administration', icon: 'shield-check' as IconName, link: '/admin' }] : []),
          ],
        },
      );
    }
    return sections;
  });

  onNavClick(): void {
    if (this.mobileOpen()) {
      this.mobileDrawerClose.emit();
    }
  }

  signIn(): void {
    this.auth.signIn(this.router.url);
  }

  signOut(): void {
    void this.auth.signOut();
  }
}
