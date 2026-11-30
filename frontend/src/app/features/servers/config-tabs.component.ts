import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { ClientConfigSet, JsonObject } from '../../core/api/models';
import { json } from '../../core/utils/format';
import { CodeBlockComponent } from '../../shared/components/code-block.component';

export type ClientKey = 'vscode' | 'cursor' | 'claude_desktop' | 'cli' | 'claude_code_plugin';

interface ClientSnippet {
  key: ClientKey;
  label: string;
  file: string;
  code: string;
  hint?: string;
}

const LABELS: Record<ClientKey, { label: string; file: string; hint?: string }> = {
  vscode: { label: 'VS Code', file: '.vscode/mcp.json' },
  cursor: { label: 'Cursor', file: '.cursor/mcp.json' },
  claude_desktop: {
    label: 'Claude Desktop',
    file: 'claude_desktop_config.json',
    hint: 'Add to claude_desktop_config.json. Replace placeholders in angle brackets with your values.',
  },
  cli: { label: 'Claude Code CLI', file: 'terminal' },
  claude_code_plugin: { label: 'Claude Code plugin', file: '.mcp.json', hint: 'MCP entry of a Claude Code plugin (as shipped by the store marketplace).' },
};

/** Per-client configuration snippets with an accessible tab list. */
@Component({
  selector: 'app-config-tabs',
  imports: [CodeBlockComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    <div class="mb-3 flex flex-wrap gap-1 rounded-lg border border-line-light bg-surface-hover/60 p-1" role="tablist" [attr.aria-label]="ariaLabel()">
      @for (s of snippets(); track s.key) {
        <button
          type="button"
          role="tab"
          class="rounded-md px-3 py-1.5 text-xs font-medium transition-colors"
          [class.bg-surface-card]="s.key === active()?.key"
          [class.text-ink]="s.key === active()?.key"
          [class.shadow-sm]="s.key === active()?.key"
          [class.text-ink-tertiary]="s.key !== active()?.key"
          [attr.aria-selected]="s.key === active()?.key"
          [attr.id]="idPrefix() + '-tab-' + s.key"
          [attr.aria-controls]="idPrefix() + '-panel'"
          (click)="selected.set(s.key)"
        >
          {{ s.label }}
        </button>
      }
    </div>
    @if (active(); as s) {
      <div role="tabpanel" [attr.id]="idPrefix() + '-panel'" [attr.aria-labelledby]="idPrefix() + '-tab-' + s.key">
        @if (s.hint) {
          <p class="mb-3 text-sm text-ink-tertiary">{{ s.hint }}</p>
        }
        <app-code-block [title]="prefix() + s.file" [code]="s.code" />
      </div>
    }
  `,
})
export class ConfigTabsComponent {
  readonly data = input.required<ClientConfigSet & { claude_code_plugin?: JsonObject }>();
  readonly order = input<ClientKey[]>(['vscode', 'cursor', 'claude_desktop', 'cli', 'claude_code_plugin']);
  readonly prefix = input('');
  readonly idPrefix = input('clients');
  readonly ariaLabel = input('MCP clients');
  protected readonly selected = signal<ClientKey | null>(null);

  protected readonly snippets = computed<ClientSnippet[]>(() => {
    const data = this.data();
    return this.order()
      .filter((key) => data[key] !== undefined && data[key] !== null)
      .map((key) => {
        const value = data[key];
        return { key, ...LABELS[key], code: typeof value === 'string' ? value : json(value) };
      });
  });

  protected readonly active = computed<ClientSnippet | null>(() => {
    const list = this.snippets();
    return list.find((s) => s.key === this.selected()) ?? list[0] ?? null;
  });
}
