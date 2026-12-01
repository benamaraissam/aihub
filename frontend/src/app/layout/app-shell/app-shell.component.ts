import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { AppHeaderComponent } from '../app-header/app-header.component';
import { AppSidebarComponent } from '../app-sidebar/app-sidebar.component';

const COLLAPSED_KEY = 'mcp-store-sidebar-collapsed';
const MOBILE_QUERY = '(max-width: 768px)';

/**
 * Layout of the signed-in pages (sidebar + header + content), used as the component of the protected parent route.
 * Being a route component, it is created once when the first signed-in page opens and keeps its own outlet, so
 * pages are never rendered twice (once full screen, once in the shell) after sign-in or on reload.
 */
@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, AppSidebarComponent, AppHeaderComponent],
  templateUrl: './app-shell.component.html',
  styleUrl: './app-shell.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppShellComponent {
  private readonly router = inject(Router);

  protected readonly collapsed = signal(readCollapsed());
  protected readonly mobileOpen = signal(false);
  protected readonly isMobile = signal(false);

  constructor() {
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
}

function readCollapsed(): boolean {
  try {
    return localStorage.getItem(COLLAPSED_KEY) === '1';
  } catch {
    return false;
  }
}
