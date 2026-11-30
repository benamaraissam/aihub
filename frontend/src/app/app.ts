import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { AuthService } from './core/auth/auth.service';
import { isPublicAuthPath } from './core/auth/oidc-config.loader';
import { BootService } from './core/services/boot.service';
import { ThemeService } from './core/services/theme.service';
import { AppHeaderComponent } from './layout/app-header/app-header.component';
import { AppSidebarComponent } from './layout/app-sidebar/app-sidebar.component';
import { IconComponent } from './shared/icon/icon.component';

const COLLAPSED_KEY = 'mcp-store-sidebar-collapsed';
const MOBILE_QUERY = '(max-width: 768px)';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, AppSidebarComponent, AppHeaderComponent, IconComponent],
  templateUrl: './app.html',
  styleUrl: './app.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  protected readonly boot = inject(BootService);
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly collapsed = signal(readCollapsed());
  protected readonly mobileOpen = signal(false);
  protected readonly isMobile = signal(false);
  protected readonly year = new Date().getFullYear();

  private readonly url = toSignal(
    this.router.events.pipe(
      filter((e): e is NavigationEnd => e instanceof NavigationEnd),
      map((e) => e.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );
  protected readonly isPublicAuthRoute = computed(() => isPublicAuthPath(this.url() || window.location.pathname));

  constructor() {
    inject(ThemeService); // applies the persisted theme immediately
    const media = window.matchMedia(MOBILE_QUERY);
    const update = (): void => {
      this.isMobile.set(media.matches);
      if (!media.matches) this.mobileOpen.set(false);
    };
    update();
    media.addEventListener?.('change', update);
    inject(DestroyRef).onDestroy(() => media.removeEventListener?.('change', update));
    this.router.events.pipe(filter((e): e is NavigationEnd => e instanceof NavigationEnd)).subscribe(() => this.mobileOpen.set(false));
  }

  protected toggleSidebar(): void {
    this.mobileOpen.update((v) => !v);
  }

  protected toggleCollapse(): void {
    this.collapsed.update((v) => !v);
    try {
      localStorage.setItem(COLLAPSED_KEY, this.collapsed() ? '1' : '0');
    } catch {
      /* storage unavailable */
    }
  }

  protected focusMain(): void {
    document.getElementById('main-content')?.focus();
  }

  protected reload(): void {
    window.location.reload();
  }
}

function readCollapsed(): boolean {
  try {
    return localStorage.getItem(COLLAPSED_KEY) === '1';
  } catch {
    return false;
  }
}
