import { ChangeDetectionStrategy, Component, computed, effect, inject, input, model, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { map } from 'rxjs';
import { ApiService } from '../../core/api/api.service';
import { SkillSummary } from '../../core/api/models';
import { IconComponent } from '../icon/icon.component';
import { SkillIconComponent } from './skill-icon.component';

/** Lowercase skill name as the store stores it (`pdf-processing`). */
function normalize(name: string): string {
  return name.trim().toLowerCase();
}

/**
 * Picks published skills by name: a search box that suggests the skills the caller can see (name and description),
 * and the chosen names as removable chips. Enter adds the highlighted suggestion, or the typed name as is;
 * Backspace on an empty box removes the last chip.
 */
@Component({
  selector: 'app-skill-picker',
  imports: [FormsModule, IconComponent, SkillIconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="input-field flex h-auto min-h-9 flex-wrap items-center gap-1.5 py-1.5" (click)="box.focus()">
      @for (n of names(); track n) {
        <span class="badge badge-secondary gap-1 font-mono" data-testid="skill-chip">
          {{ n }}
          <button type="button" class="rounded hover:text-ink" [attr.aria-label]="'Remove ' + n" (click)="remove(n); $event.stopPropagation()">
            <app-icon name="x" [size]="12" />
          </button>
        </span>
      }
      <div class="relative min-w-[10rem] flex-1">
        <input
          #box
          [id]="inputId()"
          type="text"
          class="w-full bg-transparent font-mono text-sm outline-none placeholder:text-ink-muted"
          autocomplete="off"
          role="combobox"
          aria-autocomplete="list"
          [attr.aria-expanded]="open() && suggestions().length > 0"
          [attr.aria-controls]="inputId() + '-list'"
          [attr.aria-activedescendant]="open() && suggestions().length ? inputId() + '-opt-' + active() : null"
          [placeholder]="names().length ? 'Add a skill…' : placeholder()"
          data-testid="skill-picker-input"
          [ngModel]="query()"
          (ngModelChange)="type($event)"
          (focus)="open.set(true)"
          (blur)="blur()"
          (keydown)="key($event)"
        />
      </div>
    </div>
    @if (open() && suggestions().length) {
      <div class="relative">
        <ul [id]="inputId() + '-list'" class="card absolute z-20 mt-1 max-h-64 w-full overflow-auto p-1 shadow-lg" role="listbox">
          @for (s of suggestions(); track s.id; let i = $index) {
            <li
              [id]="inputId() + '-opt-' + i"
              role="option"
              [attr.aria-selected]="i === active()"
              class="flex cursor-pointer items-center gap-2 rounded-md px-2 py-1.5 text-sm"
              [class.bg-surface-hover]="i === active()"
              data-testid="skill-suggestion"
              (mousedown)="$event.preventDefault()"
              (mouseenter)="active.set(i)"
              (click)="add(s.name)"
            >
              <app-skill-icon [iconUrl]="s.icon_url" size="sm" />
              <span class="min-w-0">
                <span class="block truncate font-mono text-ink">{{ s.name }}</span>
                <span class="block truncate text-xs text-ink-tertiary">{{ s.description }}</span>
              </span>
            </li>
          }
        </ul>
      </div>
    }
  `,
})
export class SkillPickerComponent {
  private readonly api = inject(ApiService);

  /** Chosen skill names (lowercase, distinct). */
  readonly names = model<string[]>([]);
  readonly inputId = input('skill-picker');
  readonly placeholder = input('Search published skills…');

  protected readonly query = signal('');
  protected readonly open = signal(false);
  protected readonly active = signal(0);
  private readonly debounced = signal('');

  private readonly results = rxResource({
    params: () => (this.open() ? { q: this.debounced() } : undefined),
    stream: ({ params }) =>
      this.api.listSkills({ q: params.q || undefined, sort: params.q ? undefined : 'popular', page_size: 10 }).pipe(map((p) => p.items)),
  });

  protected readonly suggestions = computed<SkillSummary[]>(() => {
    const taken = new Set(this.names());
    return (this.results.value() ?? []).filter((s) => !taken.has(s.name)).slice(0, 8);
  });

  constructor() {
    effect((onCleanup) => {
      const q = this.query().trim();
      const handle = setTimeout(() => this.debounced.set(q), 200);
      onCleanup(() => clearTimeout(handle));
    });
  }

  protected type(value: string): void {
    // A comma or a space ends a name: "pdf-processing, " adds it, like the plain text field did.
    const parts = value.split(/[\s,;]+/);
    const rest = parts.pop() ?? '';
    parts.filter((p) => p.trim()).forEach((p) => this.add(p, false));
    this.query.set(rest);
    this.active.set(0);
    this.open.set(true);
  }

  protected key(event: KeyboardEvent): void {
    const count = this.suggestions().length;
    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault();
        this.open.set(true);
        if (count) this.active.set((this.active() + 1) % count);
        break;
      case 'ArrowUp':
        event.preventDefault();
        if (count) this.active.set((this.active() - 1 + count) % count);
        break;
      case 'Enter': {
        const pick = this.open() && count ? this.suggestions()[Math.min(this.active(), count - 1)].name : this.query();
        if (pick.trim()) {
          event.preventDefault();
          this.add(pick);
        }
        break;
      }
      case 'Escape':
        if (this.open()) {
          event.preventDefault();
          event.stopPropagation();
          this.open.set(false);
        }
        break;
      case 'Backspace':
        if (!this.query() && this.names().length) {
          this.remove(this.names()[this.names().length - 1]);
        }
        break;
    }
  }

  /** Leaving the box keeps what was typed, so a name is not lost when the form is submitted. */
  protected blur(): void {
    this.open.set(false);
    if (this.query().trim()) this.add(this.query());
  }

  protected add(name: string, clear = true): void {
    const n = normalize(name);
    if (n && !this.names().includes(n)) {
      this.names.set([...this.names(), n]);
    }
    if (clear) {
      this.query.set('');
      this.active.set(0);
    }
  }

  protected remove(name: string): void {
    this.names.set(this.names().filter((n) => n !== name));
  }
}
