import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatDialog } from '@angular/material/dialog';
import { MatTabsModule } from '@angular/material/tabs';
import { RouterLink } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { canManage, ServerDetail, ServerTools } from '../../core/api/models';
import { SharingPanelComponent } from '../../shared/components/sharing-panel.component';
import { AuthService } from '../../core/auth/auth.service';
import { NotifyService } from '../../core/services/notify.service';
import { AppTitleStrategy } from '../../core/services/title.strategy';
import { CompactNumberPipe, ShortDatePipe, TimeAgoPipe } from '../../core/utils/format.pipes';
import { AvatarComponent } from '../../shared/components/avatar.component';
import { AuthTypeBadgeComponent, StatusBadgeComponent, TransportBadgeComponent } from '../../shared/components/catalog-badges';
import { EmptyStateComponent } from '../../shared/components/empty-state.component';
import { MarkdownComponent } from '../../shared/components/markdown.component';
import { repositoryFileUrl } from '../../core/utils/repository-links';
import { IconUploadComponent } from '../../shared/components/icon-upload.component';
import { ServerIconComponent } from '../../shared/components/server-icon.component';
import { IconComponent } from '../../shared/icon/icon.component';
import { AddVersionDialogComponent, AddVersionData } from './add-version-dialog.component';
import { AuthTabComponent } from './auth-tab.component';
import { BundledSkillsComponent } from './bundled-skills.component';
import { InstallTabComponent } from './install-tab.component';
import { ReviewsTabComponent } from './reviews-tab.component';
import { ServerSettingsComponent } from './server-settings.component';
import { ToolsTabComponent } from './tools-tab.component';

const TABS = ['overview', 'install', 'tools', 'auth', 'versions', 'reviews', 'skills', 'sharing', 'settings'] as const;
/** Old deep links: the connection settings now live in the Authentication tab. */
const TAB_ALIASES: Record<string, TabKey> = { connection: 'auth' };
type TabKey = (typeof TABS)[number];

@Component({
  selector: 'app-server-detail-page',
  imports: [
    RouterLink,
    MatTabsModule,
    IconComponent,
    ServerIconComponent,
    IconUploadComponent,
    AuthTypeBadgeComponent,
    TransportBadgeComponent,
    StatusBadgeComponent,
    AvatarComponent,
    MarkdownComponent,
    EmptyStateComponent,
    InstallTabComponent,
    AuthTabComponent,
    ReviewsTabComponent,
    ToolsTabComponent,
    BundledSkillsComponent,
    SharingPanelComponent,
    CompactNumberPipe,
    ShortDatePipe,
    TimeAgoPipe,
    ServerSettingsComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './server-detail.page.html',
})
export class ServerDetailPage {
  private readonly api = inject(ApiService);
  private readonly dialog = inject(MatDialog);
  private readonly notify = inject(NotifyService);
  private readonly titles = inject(AppTitleStrategy);
  protected readonly auth = inject(AuthService);

  readonly slug = input.required<string>();
  /** Optional deep link to a tab, e.g. `?tab=install`. */
  readonly tab = input<string>();

  protected readonly installing = signal(false);
  protected readonly selectedTab = signal(0);

  protected readonly server = rxResource({
    // Re-fetch when the session changes (the `installed` flag depends on the caller).
    params: () => ({ slug: this.slug(), signedIn: this.auth.isAuthenticated() }),
    stream: ({ params }) => this.api.server(params.slug),
  });

  protected readonly tabs = computed<TabKey[]>(() => {
    const s = this.server.hasValue() ? this.server.value() : null;
    return TABS.filter(
      (t) =>
        (t !== 'skills' || !!s?.latest_version?.bundled_skills.length || (!!s?.latest_version && canManage(s.access))) &&
        (t !== 'sharing' || canManage(s?.access)) &&
        (t !== 'settings' || canManage(s?.access)),
    );
    // Same keys, same list: reloading the server (e.g. after saving its connection) must not reset the selected tab.
  }, { equal: (a, b) => a.join() === b.join() });

  protected readonly hosted = computed(() => {
    const s = this.server.hasValue() ? this.server.value() : null;
    return !!s && s.gateway_enabled && s.latest_version?.transport === 'stdio';
  });

  protected readonly canManage = computed(() => canManage(this.server.hasValue() ? this.server.value().access : undefined));

  protected readonly serverJsonUrl = computed(() => this.api.serverJsonUrl(this.slug()));

  constructor() {
    effect(() => {
      if (this.server.hasValue()) {
        this.titles.setPageTitle(this.server.value().title);
      }
    });
    effect(() => {
      const requested = this.tab() ?? 'overview';
      const index = this.tabs().indexOf(TAB_ALIASES[requested] ?? (requested as TabKey));
      this.selectedTab.set(index < 0 ? 0 : index);
    });
  }

  /** Saving the connection updates the declared authentication shown on the page. */
  protected connectionSaved(): void {
    this.server.reload();
  }

  /** Tools read from the running server: patch the local copy (badge count, tab content) without refetching. */
  protected toolsDiscovered(result: ServerTools): void {
    this.server.update((current) => {
      if (!current?.latest_version) return current;
      const latest = { ...current.latest_version, tools: result.tools };
      return { ...current, latest_version: latest, versions: current.versions.map((v) => (v.id === latest.id ? latest : v)) };
    });
  }

  /** Bundled skills edited in place: patch the latest version's list (tab visibility, Publish new version prefill). */
  protected skillsSaved(names: string[]): void {
    this.server.update((current) => {
      if (!current?.latest_version) return current;
      const latest = { ...current.latest_version, bundled_skills: names };
      return { ...current, latest_version: latest, versions: current.versions.map((v) => (v.id === latest.id ? latest : v)) };
    });
  }

  protected setIcon(iconUrl: string | null): void {
    this.server.update((current) => (current ? { ...current, icon_url: iconUrl } : current));
  }

  /** Details saved in Settings: keep the selected tab, show the new values. */
  protected settingsSaved(server: ServerDetail): void {
    this.server.set(server);
  }

  protected openFromSettings(target: 'version' | 'skills' | 'auth' | 'sharing'): void {
    if (target === 'version') this.openAddVersion();
    else this.selectTab(target);
  }

  /** Settings tab, scrolled to its delete section (rendered lazily with the tab). */
  protected openDelete(): void {
    this.selectTab('settings');
    setTimeout(() => document.getElementById('danger-title')?.scrollIntoView({ behavior: 'smooth', block: 'center' }), 150);
  }

  protected selectTab(key: TabKey): void {
    const index = this.tabs().indexOf(key);
    if (index >= 0) this.selectedTab.set(index);
  }

  /** Relative README links point at the file in the server's repository (GitHub or GitLab). */
  protected readonly readmeLinkHref = (href: string): string | null =>
    repositoryFileUrl(this.server.hasValue() ? this.server.value().repository_url : null, href);

  /** A relative README link the store cannot place (no GitHub/GitLab repository): say where it lives. */
  protected openReadmeLink(href: string): void {
    this.notify.error(`${href} is a file of the server's repository; open the repository to read it`);
  }

  protected toggleInstall(): void {
    if (!this.server.hasValue()) return;
    const s = this.server.value();
    this.installing.set(true);
    (s.installed ? this.api.uninstallServer(s.slug) : this.api.installServer(s.slug)).subscribe({
      next: (res) => {
        this.installing.set(false);
        this.server.update((current) => (current ? { ...current, installed: res.installed, install_count: res.install_count } : current));
        this.notify.success(res.installed ? 'Saved to your Dashboard' : 'Removed from your Dashboard');
      },
      error: (e: unknown) => {
        this.installing.set(false);
        this.notify.error(e instanceof Error ? e.message : 'Could not update your saved items');
      },
    });
  }

  protected openAddVersion(): void {
    if (!this.server.hasValue()) return;
    this.dialog
      .open<AddVersionDialogComponent, AddVersionData>(AddVersionDialogComponent, { data: { server: this.server.value() }, width: '520px', maxWidth: '95vw' })
      .afterClosed()
      .subscribe((v) => {
        if (v) {
          this.notify.success(`Version ${v.version} published`);
          this.server.reload();
        }
      });
  }
}
