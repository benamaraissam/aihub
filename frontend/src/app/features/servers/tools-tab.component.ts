import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { ApiService } from '../../core/api/api.service';
import { canManage, JsonObject, ServerDetail, ServerTools, ToolManifest } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { json } from '../../core/utils/format';
import { CodeBlockComponent } from '../../shared/components/code-block.component';
import { IconComponent } from '../../shared/icon/icon.component';

/** A tool parameter, read from the tool's JSON Schema. */
export interface ToolParameter {
  name: string;
  type: string | null;
  description: string | null;
  required: boolean;
}

/** Top-level parameters of a tool's `inputSchema` (required ones first). */
export function toolParameters(schema: JsonObject | null | undefined): ToolParameter[] {
  const properties = schema?.['properties'];
  if (!properties || typeof properties !== 'object' || Array.isArray(properties)) return [];
  const required = new Set(Array.isArray(schema?.['required']) ? (schema['required'] as unknown[]).filter((r): r is string => typeof r === 'string') : []);
  return Object.entries(properties as Record<string, unknown>)
    .map(([name, value]) => {
      const prop = value && typeof value === 'object' && !Array.isArray(value) ? (value as Record<string, unknown>) : {};
      return {
        name,
        type: typeof prop['type'] === 'string' ? prop['type'] : null,
        description: typeof prop['description'] === 'string' ? prop['description'] : null,
        required: required.has(name),
      };
    })
    .sort((a, b) => Number(b.required) - Number(a.required));
}

/**
 * The tools of the latest version. Managers read them from the running server (remote URL with the store's
 * credentials, or the package in the gateway); that happens automatically the first time the list is empty.
 */
@Component({
  selector: 'app-tools-tab',
  imports: [IconComponent, CodeBlockComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="space-y-4 text-sm">
      @if (canDiscover()) {
        <div class="flex flex-wrap items-center justify-between gap-2">
          <p class="text-ink-tertiary">
            @if (tools().length) {
              {{ tools().length }} {{ tools().length === 1 ? 'tool' : 'tools' }} in version {{ server().latest_version?.version }}.
            } @else {
              Read the tools from the server to show them here.
            }
          </p>
          <button type="button" class="btn btn-outline btn-sm" [disabled]="busy()" (click)="discover()" data-testid="discover-tools">
            <app-icon name="refresh-cw" [size]="14" [class.animate-spin]="busy()" /> {{ busy() ? 'Reading tools…' : 'Refresh from server' }}
          </button>
        </div>
      }

      @if (error(); as e) {
        <div class="alert alert-error" data-testid="discover-error"><span>{{ e }}</span></div>
      }

      @if (tools().length) {
        <div class="divide-line rounded-xl border border-line-light">
          @for (tool of tools(); track tool.name) {
            <div class="p-4" data-testid="tool">
              <div class="font-mono text-sm font-semibold text-ink">{{ tool.name }}</div>
              @if (tool.description; as d) {
                <p class="mt-1 whitespace-pre-line text-ink-secondary" [class.line-clamp-3]="!expanded().has(tool.name)">{{ d }}</p>
                @if (d.length > 240 || d.split('\n').length > 3) {
                  <button type="button" class="mt-1 text-xs font-medium text-primary-600 hover:underline dark:text-primary-400" (click)="toggle(tool.name)">
                    {{ expanded().has(tool.name) ? 'Show less' : 'Show more' }}
                  </button>
                }
              }
              @if (parameters(tool); as params) {
                @if (params.length) {
                  <ul class="mt-3 flex flex-wrap gap-1.5" aria-label="Parameters">
                    @for (p of params; track p.name) {
                      <li class="badge badge-secondary font-mono" [attr.title]="p.description">
                        {{ p.name }}@if (p.type) {<span class="text-ink-tertiary">: {{ p.type }}</span>}@if (p.required) {<span class="text-danger-600">*</span>}
                      </li>
                    }
                  </ul>
                }
              }
              @if (tool.inputSchema) {
                <details class="mt-2">
                  <summary class="cursor-pointer text-xs text-ink-tertiary">Input schema</summary>
                  <app-code-block class="mt-2" title="inputSchema" [code]="json(tool.inputSchema)" maxHeight="320px" />
                </details>
              }
            </div>
          }
        </div>
      } @else if (!busy() && !error()) {
        <p class="text-ink-tertiary">
          {{ canDiscover() ? 'The server exposes no tools.' : 'The publisher did not declare the tools of this server.' }}
        </p>
      }
    </div>
  `,
})
export class ToolsTabComponent {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);

  readonly server = input.required<ServerDetail>();
  /** Emitted after the tools were read and saved, so the page can update its copy of the server. */
  readonly discovered = output<ServerTools>();

  protected readonly json = json;
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  /** Tools whose long description is shown in full. */
  protected readonly expanded = signal<ReadonlySet<string>>(new Set());
  protected readonly tools = computed<ToolManifest[]>(() => this.server().latest_version?.tools ?? []);

  /** Managers of a remote server, or of a package the gateway runs. */
  protected readonly canDiscover = computed(() => {
    const s = this.server();
    return canManage(s.access) && !!s.latest_version && (s.latest_version.transport !== 'stdio' || s.gateway_enabled);
  });

  private autoDiscovered = false;

  constructor() {
    effect(() => {
      if (!this.autoDiscovered && this.canDiscover() && this.tools().length === 0) {
        this.autoDiscovered = true;
        untracked(() => this.discover(true));
      }
    });
  }

  protected toggle(name: string): void {
    this.expanded.update((current) => {
      const next = new Set(current);
      if (!next.delete(name)) next.add(name);
      return next;
    });
  }

  protected parameters(tool: ToolManifest): ToolParameter[] {
    return toolParameters(tool.inputSchema);
  }

  protected discover(automatic = false): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.discoverTools(this.server().slug).subscribe({
      next: (result) => {
        this.busy.set(false);
        this.discovered.emit(result);
        if (!automatic) this.notify.success(`${result.tools.length} ${result.tools.length === 1 ? 'tool' : 'tools'} read from the server`);
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.error.set(e instanceof Error ? e.message : 'The server could not be reached');
      },
    });
  }
}
