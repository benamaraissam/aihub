import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatTabsModule } from '@angular/material/tabs';
import { RouterLink } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { JsonObject, canManage } from '../../core/api/models';
import { SharingPanelComponent } from '../../shared/components/sharing-panel.component';
import { SkillSettingsComponent } from './skill-settings.component';
import { AuthService } from '../../core/auth/auth.service';
import { AppConfigService } from '../../core/config/app-config.service';
import { storeSnippets } from '../../core/utils/mcp-snippets';
import { NotifyService } from '../../core/services/notify.service';
import { AppTitleStrategy } from '../../core/services/title.strategy';
import { json } from '../../core/utils/format';
import { BytesPipe, CompactNumberPipe, ShortDatePipe, TimeAgoPipe } from '../../core/utils/format.pipes';
import { AvatarComponent } from '../../shared/components/avatar.component';
import { StatusBadgeComponent } from '../../shared/components/catalog-badges';
import { CodeBlockComponent } from '../../shared/components/code-block.component';
import { ShellSnippetComponent } from '../../shared/components/shell-snippet.component';
import { EmptyStateComponent } from '../../shared/components/empty-state.component';
import { MarkdownComponent } from '../../shared/components/markdown.component';
import { IconComponent } from '../../shared/icon/icon.component';
import { FileBrowserComponent } from './file-browser.component';
import { FileViewerComponent } from './file-viewer.component';
import { IconUploadComponent } from '../../shared/components/icon-upload.component';
import { SkillIconComponent } from '../../shared/components/skill-icon.component';
import { resolveSkillPath, skillFileUrl } from './skill-paths';

function display(value: unknown): string {
  if (value === null || value === undefined) return '';
  return typeof value === 'object' ? JSON.stringify(value) : String(value);
}

@Component({
  selector: 'app-skill-detail-page',
  imports: [
    RouterLink,
    MatTabsModule,
    IconComponent,
    StatusBadgeComponent,
    AvatarComponent,
    CodeBlockComponent,
    MarkdownComponent,
    EmptyStateComponent,
    FileBrowserComponent,
    FileViewerComponent,
    SharingPanelComponent,
    IconUploadComponent,
    SkillIconComponent,
    BytesPipe,
    CompactNumberPipe,
    ShortDatePipe,
    TimeAgoPipe,
    SkillSettingsComponent,
    ShellSnippetComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './skill-detail.page.html',
})
export class SkillDetailPage {
  private readonly api = inject(ApiService);
  private readonly config = inject(AppConfigService);
  private readonly notify = inject(NotifyService);
  private readonly titles = inject(AppTitleStrategy);
  protected readonly auth = inject(AuthService);

  readonly name = input.required<string>();
  /** `?file=reference/guide.md`: open that file in the Files tab (links between skill files use it). */
  readonly file = input<string | undefined>(undefined);

  protected readonly selectedVersion = signal<string | null>(null);
  protected readonly installing = signal(false);
  protected readonly syncing = signal(false);

  protected readonly skill = rxResource({
    params: () => ({ name: this.name(), signedIn: this.auth.isAuthenticated() }),
    stream: ({ params }) => this.api.skill(params.name),
  });

  /** Tabs: SKILL.md, Files, Use, Versions, then Sharing and Settings for managers. */
  protected readonly selectedTab = signal(0);
  protected readonly settingsTab = 5;

  /** Settings tab, scrolled to its delete section (rendered lazily with the tab). */
  protected openDelete(): void {
    this.selectedTab.set(this.settingsTab);
    setTimeout(() => document.getElementById('skill-danger-title')?.scrollIntoView({ behavior: 'smooth', block: 'center' }), 150);
  }

  /** File the Files tab opens (set by links in SKILL.md). */
  protected readonly openFile = signal<{ path: string } | undefined>(undefined);
  protected readonly filesTab = 1;

  /** Address of a relative link in SKILL.md, for opening it in a new tab. */
  protected readonly skillLinkHref = (href: string): string | null => {
    const path = resolveSkillPath('SKILL.md', href);
    return path ? skillFileUrl(this.name(), path) : null;
  };

  /** A relative link in SKILL.md (e.g. `reference/guide.md`): opens that file in the Files tab. */
  protected openSkillLink(href: string): void {
    const path = resolveSkillPath('SKILL.md', href);
    if (!path || !this.showFile(path)) {
      this.notify.error(`${href} is not a file of this skill`);
    }
  }

  private showFile(path: string): boolean {
    if (!this.version()?.files.some((f) => f.path === path)) return false;
    this.openFile.set({ path });
    this.selectedTab.set(this.filesTab);
    return true;
  }

  private readonly openFromUrl = effect(() => {
    const path = this.file();
    if (path && this.skill.hasValue()) untracked(() => this.showFile(path));
  });

  protected readonly canManage = computed(() => canManage(this.skill.hasValue() ? this.skill.value().access : undefined));

  protected readonly version = computed(() => {
    if (!this.skill.hasValue()) return null;
    const s = this.skill.value();
    return s.versions.find((v) => v.version === this.selectedVersion()) ?? s.latest_version ?? s.versions[0] ?? null;
  });

  protected readonly isLatest = computed(() => {
    const s = this.skill.hasValue() ? this.skill.value() : null;
    return !!s && this.version()?.id === s.latest_version?.id;
  });

  protected readonly frontmatter = computed(() => {
    const fm: JsonObject = this.version()?.frontmatter ?? {};
    const meta = fm['metadata'];
    return {
      entries: Object.entries(fm)
        .filter(([k]) => k !== 'metadata')
        .map(([k, v]) => [k, display(v)] as const),
      metadata: meta && typeof meta === 'object' ? Object.entries(meta as JsonObject).map(([k, v]) => [k, display(v)] as const) : [],
    };
  });

  protected readonly metadataAuthor = computed(() => {
    const meta = this.version()?.frontmatter['metadata'];
    const author = meta && typeof meta === 'object' ? (meta as JsonObject)['author'] : undefined;
    return typeof author === 'string' ? author : null;
  });

  protected readonly downloadUrl = computed(() => this.api.skillDownloadUrl(this.name(), this.version()?.version));

  /** Which store endpoint the snippets use: every visible skill (`/mcp`) or only saved ones (`/mcp/saved`). */
  protected readonly savedOnly = signal(false);

  protected readonly snippets = computed(() => {
    const name = this.name();
    const base = this.config.apiOrigin;
    const mcp = storeSnippets(base, undefined, this.savedOnly());
    return {
      mcpUrl: mcp.url,
      mcpVscode: mcp.vscode,
      mcpClaudeCode: mcp.claudeCode,
      download: `curl -L "${base}/api/skills/${name}/download" -o ${name}.zip\nunzip -o ${name}.zip -d ~/.claude/skills/`,
      downloadWindows: `Invoke-WebRequest "${base}/api/skills/${name}/download" -OutFile ${name}.zip\nExpand-Archive ${name}.zip -DestinationPath "$HOME\\.claude\\skills" -Force`,
      skillsGet: json({ method: 'skills/get', params: { uri: `skill://${name}/SKILL.md` } }),
      resourcesRead: json({ method: 'resources/read', params: { uri: `skill://${name}/SKILL.md` } }),
      toolCall: json({ name: 'get_skill', arguments: { name, version: this.version()?.version } }),
      raw: `${base}/api/skills/${name}/SKILL.md`,
    };
  });

  constructor() {
    effect(() => {
      if (this.skill.hasValue()) {
        this.titles.setPageTitle(this.skill.value().name);
      }
    });
  }

  protected toggleInstall(): void {
    if (!this.skill.hasValue()) return;
    const s = this.skill.value();
    this.installing.set(true);
    (s.installed ? this.api.uninstallSkill(s.name) : this.api.installSkill(s.name)).subscribe({
      next: (res) => {
        this.installing.set(false);
        this.skill.update((current) => (current ? { ...current, installed: res.installed, install_count: res.install_count } : current));
        this.notify.success(res.installed ? 'Saved to your Dashboard' : 'Removed from your Dashboard');
      },
      error: (e: unknown) => {
        this.installing.set(false);
        this.notify.error(e instanceof Error ? e.message : 'Could not update your saved items');
      },
    });
  }

  protected setIcon(iconUrl: string | null): void {
    this.skill.update((current) => (current ? { ...current, icon_url: iconUrl } : current));
  }

  protected syncNow(): void {
    if (!this.skill.hasValue()) return;
    this.syncing.set(true);
    this.api.syncSkill(this.skill.value().name).subscribe({
      next: (r) => {
        this.syncing.set(false);
        if (r.error) this.notify.error(r.error);
        else this.notify.success(r.updated ? `Version ${r.version} published` : 'Already up to date');
        this.skill.reload();
      },
      error: (e: unknown) => {
        this.syncing.set(false);
        this.notify.error(e instanceof Error ? e.message : 'Sync failed');
      },
    });
  }

  protected toggleAutoUpdate(autoUpdate: boolean): void {
    if (!this.skill.hasValue()) return;
    this.syncing.set(true);
    this.api.updateSkillSource(this.skill.value().name, autoUpdate).subscribe({
      next: (s) => {
        this.syncing.set(false);
        this.skill.set(s);
      },
      error: (e: unknown) => {
        this.syncing.set(false);
        this.notify.error(e instanceof Error ? e.message : 'Could not change auto-update');
      },
    });
  }
}
