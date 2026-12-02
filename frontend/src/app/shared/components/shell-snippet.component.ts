import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { CodeBlockComponent } from './code-block.component';

export type Shell = 'unix' | 'windows';

const STORAGE_KEY = 'mcp-store.shell';

/** The shell to show first: the one the user picked last, else the visitor's OS. */
export function preferredShell(): Shell {
  try {
    const saved = localStorage.getItem(STORAGE_KEY);
    if (saved === 'unix' || saved === 'windows') return saved;
  } catch {
    // storage unavailable (private mode, blocked): fall back to the OS
  }
  return typeof navigator !== 'undefined' && /windows/i.test(navigator.userAgent) ? 'windows' : 'unix';
}

/** A terminal command in two flavours: macOS / Linux (bash, zsh) and Windows (PowerShell). */
@Component({
  selector: 'app-shell-snippet',
  imports: [CodeBlockComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block space-y-2' },
  template: `
    <div class="segmented" role="group" aria-label="Operating system">
      <button type="button" [attr.aria-pressed]="shell() === 'unix'" (click)="pick('unix')" data-testid="shell-unix">macOS / Linux</button>
      <button type="button" [attr.aria-pressed]="shell() === 'windows'" (click)="pick('windows')" data-testid="shell-windows">Windows</button>
    </div>
    <app-code-block [title]="shell() === 'windows' ? 'PowerShell' : 'terminal'" [code]="code()" />
  `,
})
export class ShellSnippetComponent {
  readonly unix = input.required<string>();
  readonly windows = input.required<string>();

  protected readonly shell = signal<Shell>(preferredShell());
  protected readonly code = computed(() => (this.shell() === 'windows' ? this.windows() : this.unix()));

  protected pick(shell: Shell): void {
    this.shell.set(shell);
    try {
      localStorage.setItem(STORAGE_KEY, shell);
    } catch {
      // not remembered: fine
    }
  }
}
