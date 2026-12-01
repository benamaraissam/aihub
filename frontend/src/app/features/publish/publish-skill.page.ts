import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { MatTabsModule } from '@angular/material/tabs';
import { Router } from '@angular/router';
import { switchMap, timer } from 'rxjs';
import { ApiService } from '../../core/api/api.service';
import { SkillDetail, SkillFileInput, SkillPublishInput, Visibility } from '../../core/api/models';
import { VisibilityPickerComponent } from '../../shared/components/visibility-picker.component';
import { NotifyService } from '../../core/services/notify.service';
import { splitList } from '../../core/utils/format';
import { BytesPipe } from '../../core/utils/format.pipes';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { PageHeaderComponent } from '../../shared/components/page-header.component';
import { IconComponent } from '../../shared/icon/icon.component';
import { DevOpsImportComponent } from './devops-import.component';
import { IconUploadComponent } from '../../shared/components/icon-upload.component';

export const SKILL_TEMPLATE = `---
name: my-skill
description: What this skill does and when the agent should use it. Be specific - this is the only text the agent sees before deciding to load the skill.
license: MIT
allowed-tools: Read Grep Bash
metadata:
  author: your-name
---
# My skill

## When to use
Describe the trigger conditions.

## Steps
1. ...
2. ...

## References
See references/guide.md for details.
`;

export const VALIDATION_DEBOUNCE_MS = 400;
const MAX_ZIP_BYTES = 20 * 1024 * 1024;

export interface SkillMeta {
  version: string;
  changelog: string;
  tags: string;
  category_slug: string;
  repository_url: string;
  visibility: Visibility;
}

@Component({
  selector: 'app-publish-skill-page',
  imports: [FormsModule, MatTabsModule, PageHeaderComponent, ErrorAlertComponent, IconComponent, BytesPipe, VisibilityPickerComponent, DevOpsImportComponent, IconUploadComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './publish-skill.page.html',
})
export class PublishSkillPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly notify = inject(NotifyService);

  /** `?source=devops` opens the Azure DevOps tab (the OAuth sign-in comes back there). */
  readonly source = input<string>();
  readonly devopsResult = input<string | undefined>(undefined, { alias: 'devops' });
  readonly devopsError = input<string | undefined>(undefined, { alias: 'devops_error' });

  protected readonly files = signal<SkillFileInput[]>([
    { path: 'SKILL.md', content: SKILL_TEMPLATE },
    { path: 'references/guide.md', content: '# Guide\n\nSupporting material loaded on demand.\n' },
  ]);
  protected readonly active = signal('SKILL.md');
  protected readonly newPath = signal('');
  protected readonly newPathError = signal<string | null>(null);
  protected readonly meta = signal<SkillMeta>({ version: '1.0.0', changelog: '', tags: '', category_slug: '', repository_url: '', visibility: 'public' });
  protected readonly mode = signal<'editor' | 'zip' | 'devops'>('editor');
  protected readonly tabIndex = signal(0);
  protected readonly tagList = computed(() => splitList(this.meta().tags));
  protected readonly zip = signal<File | null>(null);
  protected readonly zipError = signal<string | null>(null);
  protected readonly publishing = signal(false);
  protected readonly iconFile = signal<File | null>(null);
  protected readonly publishError = signal<unknown>(null);

  protected readonly categories = rxResource({ stream: () => this.api.categories() });

  protected readonly current = computed(() => this.files().find((f) => f.path === this.active()) ?? null);

  protected readonly body = computed<SkillPublishInput>(() => {
    const m = this.meta();
    return {
      version: m.version.trim(),
      changelog: m.changelog.trim() || null,
      files: this.files(),
      tags: splitList(m.tags),
      category_slug: m.category_slug || null,
      repository_url: m.repository_url.trim() || null,
      visibility: m.visibility,
    };
  });

  /** Live dry-run validation (`POST /api/skills/validate`), debounced; a newer edit cancels the pending call. */
  protected readonly validation = rxResource({
    params: () => ({ files: this.files(), version: this.meta().version.trim() || '1.0.0' }),
    stream: ({ params }) =>
      timer(VALIDATION_DEBOUNCE_MS).pipe(switchMap(() => this.api.validateSkill({ version: params.version, files: params.files, tags: [] }))),
  });

  protected readonly canPublish = computed(() => {
    if (this.publishing() || !this.meta().version.trim()) return false;
    return this.mode() === 'zip' ? !!this.zip() : this.validation.hasValue() && !this.validation.isLoading();
  });

  constructor() {
    effect(() => {
      if (this.source() === 'devops') {
        this.tabIndex.set(2);
        this.mode.set('devops');
      }
    });
    effect(() => {
      if (this.devopsResult() === 'connected') this.notify.success('Azure DevOps connected');
    });
  }

  protected onImported(s: SkillDetail): void {
    this.notify.success(s.status === 'approved' ? `${s.name} imported` : `${s.name} submitted for review`);
    void this.router.navigate(['/skills', s.name]);
  }

  protected setMeta<K extends keyof SkillMeta>(key: K, value: SkillMeta[K]): void {
    this.meta.update((m) => ({ ...m, [key]: value }));
  }

  protected updateContent(content: string): void {
    const path = this.active();
    this.files.update((fs) => fs.map((f) => (f.path === path ? { ...f, content } : f)));
  }

  protected addFile(): void {
    const path = this.newPath().trim().replace(/^\/+/, '');
    if (!path) return;
    if (this.files().some((f) => f.path === path)) {
      this.newPathError.set('A file with this path already exists.');
      return;
    }
    if (path.endsWith('/') || path.split('/').some((segment) => segment === '' || segment.startsWith('.'))) {
      this.newPathError.set('Use a relative file path inside the skill, without hidden or parent folders.');
      return;
    }
    this.files.update((fs) => [...fs, { path, content: '' }]);
    this.active.set(path);
    this.newPath.set('');
    this.newPathError.set(null);
  }

  protected removeFile(path: string): void {
    if (path === 'SKILL.md') return;
    this.files.update((fs) => fs.filter((f) => f.path !== path));
    if (this.active() === path) this.active.set('SKILL.md');
  }

  protected onTabChange(index: number): void {
    this.tabIndex.set(index);
    this.mode.set(index === 2 ? 'devops' : index === 1 ? 'zip' : 'editor');
    this.publishError.set(null);
  }

  protected onZipSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    this.publishError.set(null);
    if (file && file.size > MAX_ZIP_BYTES) {
      this.zip.set(null);
      this.zipError.set(`The archive is ${(file.size / 1024 / 1024).toFixed(1)} MB; the limit is 20 MB.`);
      return;
    }
    if (file && !/\.zip$/i.test(file.name)) {
      this.zip.set(null);
      this.zipError.set('Choose a .zip archive of the skill folder.');
      return;
    }
    this.zipError.set(null);
    this.zip.set(file);
  }

  protected publish(): void {
    if (!this.canPublish()) return;
    this.publishing.set(true);
    this.publishError.set(null);
    const m = this.meta();
    const zip = this.zip();
    const request =
      this.mode() === 'zip' && zip
        ? this.api.uploadSkill({
            file: zip,
            fileName: zip.name,
            version: m.version.trim(),
            changelog: m.changelog,
            tags: m.tags,
            category_slug: m.category_slug,
            repository_url: m.repository_url,
            visibility: m.visibility,
          })
        : this.api.publishSkill(this.body());
    request.subscribe({
      next: (s: SkillDetail) => {
        this.notify.success(s.status === 'approved' ? 'Skill published' : 'Submitted for review');
        const icon = this.iconFile();
        if (!icon) {
          void this.router.navigate(['/skills', s.name]);
          return;
        }
        this.api.setSkillIcon(s.name, icon).subscribe({
          next: () => void this.router.navigate(['/skills', s.name]),
          error: (e: unknown) => {
            this.notify.error(`Published, but the icon was not saved: ${e instanceof Error ? e.message : 'upload failed'}`);
            void this.router.navigate(['/skills', s.name]);
          },
        });
      },
      error: (e: unknown) => {
        this.publishing.set(false);
        this.publishError.set(e);
      },
    });
  }
}
