import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { ApiService } from '../../core/api/api.service';
import { BytesPipe } from '../../core/utils/format.pipes';
import { CodeBlockComponent } from '../../shared/components/code-block.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { MarkdownComponent } from '../../shared/components/markdown.component';
import { resolveSkillPath, skillFileUrl, stripFrontmatter } from './skill-paths';

/** One skill file: Markdown files are rendered (links to other skill files emit `navigate`), others shown as code. */
@Component({
  selector: 'app-file-viewer',
  imports: [CodeBlockComponent, ErrorAlertComponent, MarkdownComponent, BytesPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block min-w-0' },
  template: `
    @if (file.error()) {
      <app-error-alert [error]="file.error()" [retryable]="true" (retry)="file.reload()" />
    } @else if (file.hasValue()) {
      @let f = file.value();
      @if (f.is_binary) {
        <div class="card p-6 text-sm text-ink-tertiary">Binary file ({{ f.size | bytes }}). Download the skill to access it.</div>
      } @else if (isMarkdown() && !showSource()) {
        <div class="card min-w-0 p-4" data-testid="markdown-preview">
          <div class="mb-3 flex items-center justify-between gap-2 border-b border-line-light pb-2">
            <span class="truncate font-mono text-xs text-ink-tertiary">{{ f.path }}</span>
            <button type="button" class="btn btn-ghost btn-sm" (click)="showSource.set(true)">Source</button>
          </div>
          <app-markdown [content]="markdown(f.content)" [linkHref]="fileHref" (linkClick)="follow($event)" />
        </div>
      } @else {
        @if (isMarkdown()) {
          <div class="mb-2 flex justify-end"><button type="button" class="btn btn-ghost btn-sm" (click)="showSource.set(false)">Preview</button></div>
        }
        <app-code-block [title]="f.path" [code]="f.content" maxHeight="600px" />
      }
    } @else {
      <div class="skeleton h-64"></div>
    }
  `,
})
export class FileViewerComponent {
  private readonly api = inject(ApiService);
  readonly name = input.required<string>();
  readonly path = input.required<string>();
  readonly version = input<string | undefined>(undefined);
  /** A link to another file of the skill was clicked: its path in the skill folder, or null if it leaves the folder. */
  readonly navigate = output<{ href: string; path: string | null }>();

  protected readonly isMarkdown = computed(() => /\.(md|markdown)$/i.test(this.path()));
  protected readonly showSource = signal(false);

  protected readonly file = rxResource({
    params: () => ({ name: this.name(), path: this.path(), version: this.version() }),
    stream: ({ params }) => this.api.skillFile(params.name, params.path, params.version),
  });

  /** Address of a link to another file of the skill (opens in a new tab). */
  protected readonly fileHref = (href: string): string | null => {
    const path = resolveSkillPath(this.path(), href);
    return path ? skillFileUrl(this.name(), path) : null;
  };

  protected markdown(content: string): string {
    return stripFrontmatter(content);
  }

  protected follow(href: string): void {
    this.navigate.emit({ href, path: resolveSkillPath(this.path(), href) });
  }
}
