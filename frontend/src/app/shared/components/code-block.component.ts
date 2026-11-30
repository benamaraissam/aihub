import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { CopyButtonComponent } from './copy-button.component';

@Component({
  selector: 'app-code-block',
  imports: [CopyButtonComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    <div class="overflow-hidden rounded-lg border border-line-light bg-surface-hover/60">
      @if (title()) {
        <div class="flex items-center justify-between gap-2 border-b border-line-light px-3 py-1 text-xs text-ink-tertiary">
          <span class="truncate font-mono">{{ title() }}</span>
          <app-copy-button [text]="code()" [label]="'Copy ' + title()" />
        </div>
      }
      <div class="relative">
        @if (!title()) {
          <div class="absolute right-1.5 top-1.5"><app-copy-button [text]="code()" /></div>
        }
        <pre class="overflow-auto p-4 font-mono text-[12.5px] leading-6 text-ink" [style.max-height]="maxHeight()" tabindex="0"><code>{{ code() }}</code></pre>
      </div>
    </div>
  `,
})
export class CodeBlockComponent {
  readonly code = input.required<string>();
  readonly title = input<string | null>(null);
  readonly maxHeight = input<string | null>(null);
}
