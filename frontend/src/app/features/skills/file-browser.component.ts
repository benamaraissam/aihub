import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal } from '@angular/core';
import { SkillFile } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { BytesPipe } from '../../core/utils/format.pipes';
import { IconComponent } from '../../shared/icon/icon.component';
import { FileViewerComponent } from './file-viewer.component';

interface FileGroup {
  dir: string;
  files: SkillFile[];
}

/** Tree of the skill folder (grouped by top-level directory) with a lazy file viewer. */
@Component({
  selector: 'app-file-browser',
  imports: [IconComponent, FileViewerComponent, BytesPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="grid gap-4 md:grid-cols-[240px_minmax(0,1fr)]">
      <nav class="card h-fit p-2 text-sm" aria-label="Skill files">
        @for (g of groups(); track g.dir) {
          <div class="mb-1">
            @if (g.dir !== '.') {
              <div class="flex items-center gap-1.5 px-2 py-1 text-xs font-medium text-ink-tertiary"><app-icon name="folder" [size]="14" /> {{ g.dir }}/</div>
            }
            @for (f of g.files; track f.path) {
              <button
                type="button"
                class="flex w-full items-center gap-2 rounded-md px-2 py-1 text-left font-mono text-xs text-ink-secondary hover:bg-surface-hover"
                [class.pl-6]="g.dir !== '.'"
                [class.is-active]="selected() === f.path"
                [attr.aria-current]="selected() === f.path ? 'true' : null"
                (click)="selected.set(f.path)"
              >
                <app-icon name="file-code-2" [size]="14" class="text-ink-muted" />
                <span class="truncate">{{ f.path.split('/').pop() }}</span>
                <span class="ml-auto shrink-0 text-ink-muted">{{ f.size | bytes }}</span>
              </button>
            }
          </div>
        } @empty {
          <p class="p-2 text-ink-tertiary">No files.</p>
        }
      </nav>
      @if (selected()) {
        <app-file-viewer [name]="name()" [path]="selected()" [version]="version()" (navigate)="go($event)" />
      }
    </div>
  `,
})
export class FileBrowserComponent {
  readonly name = input.required<string>();
  readonly files = input.required<SkillFile[]>();
  readonly version = input<string | undefined>(undefined);
  /** File to show (a new object each time, so the same file can be opened again after browsing elsewhere). */
  readonly open = input<{ path: string } | undefined>(undefined);

  private readonly notify = inject(NotifyService);

  protected readonly selected = linkedSignal(() => {
    const files = this.files();
    const wanted = this.open()?.path;
    // Another version may not have the requested file: fall back to SKILL.md.
    if (wanted && files.some((f) => f.path === wanted)) return wanted;
    return files.find((f) => f.path === 'SKILL.md')?.path ?? files[0]?.path ?? '';
  });

  /** Follows a link between skill files. */
  protected go(link: { href: string; path: string | null }): void {
    if (link.path && this.files().some((f) => f.path === link.path)) {
      this.selected.set(link.path);
    } else {
      this.notify.error(`${link.href} is not a file of this skill`);
    }
  }

  protected readonly groups = computed<FileGroup[]>(() => {
    const map = new Map<string, SkillFile[]>();
    for (const f of this.files()) {
      const dir = f.path.includes('/') ? f.path.split('/')[0] : '.';
      map.set(dir, [...(map.get(dir) ?? []), f]);
    }
    return [...map.entries()]
      .sort(([a], [b]) => (a === '.' ? -1 : b === '.' ? 1 : a.localeCompare(b)))
      .map(([dir, files]) => ({ dir, files }));
  });
}
