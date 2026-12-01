import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, input, output, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { ApiService } from '../../core/api/api.service';
import { IconResult } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { IconComponent } from '../icon/icon.component';
import { ServerIconComponent } from './server-icon.component';
import { SkillIconComponent } from './skill-icon.component';

export const ICON_MAX_BYTES = 256 * 1024;
export const ICON_TYPES = ['image/png', 'image/jpeg', 'image/webp', 'image/svg+xml'];

/** Client-side check mirroring the API rules; returns an error message or null. */
export function iconFileError(file: File): string | null {
  if (!ICON_TYPES.includes(file.type)) return 'Use a PNG, JPEG, WebP or SVG image.';
  if (file.size > ICON_MAX_BYTES) return 'The icon must be 256 KB or smaller.';
  return null;
}

/**
 * Server or skill icon with change / remove controls. With a `target` (slug or skill name) the icon is uploaded
 * right away and `iconChange` emits the new URL; without one (publish forms) the picked file is previewed and
 * emitted through `filePicked`, to be uploaded once the entry exists.
 */
@Component({
  selector: 'app-icon-upload',
  imports: [IconComponent, ServerIconComponent, SkillIconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'inline-flex shrink-0' },
  template: `
    <div class="flex items-center gap-3" [attr.aria-busy]="busy()">
      <div class="group relative shrink-0">
        <button
          type="button"
          class="block rounded-xl focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary-500"
          [disabled]="busy()"
          [attr.aria-label]="shown() ? 'Change icon' : 'Upload icon'"
          [title]="shown() ? 'Change icon' : 'Upload icon'"
          data-testid="icon-tile"
          (click)="picker.click()"
        >
          @if (kind() === 'server') {
            <app-server-icon [title]="title() || '?'" [iconUrl]="shown()" [large]="true" />
          } @else {
            <app-skill-icon [iconUrl]="shown()" size="lg" />
          }
          <span
            class="absolute inset-0 flex items-center justify-center rounded-xl bg-black/45 text-white opacity-0 transition-opacity group-hover:opacity-100"
            aria-hidden="true"
          >
            <app-icon name="upload" [size]="16" />
          </span>
        </button>
        @if (!labelled()) {
          <span
            class="pointer-events-none absolute -bottom-1.5 -right-1.5 flex h-6 w-6 items-center justify-center rounded-full border border-line bg-surface-card text-ink-secondary shadow-sm"
            aria-hidden="true"
          >
            <app-icon name="upload" [size]="12" />
          </span>
          @if (removable()) {
            <button
              type="button"
              class="absolute -right-1.5 -top-1.5 hidden h-5 w-5 items-center justify-center rounded-full border border-line bg-surface-card text-ink-tertiary shadow-sm hover:text-danger-600 group-hover:flex group-focus-within:flex"
              [disabled]="busy()"
              aria-label="Remove icon"
              title="Remove icon"
              (click)="remove()"
            >
              <app-icon name="x" [size]="11" />
            </button>
          }
        }
      </div>
      @if (labelled()) {
        <div class="min-w-0 space-y-1">
          <div class="flex flex-wrap gap-1.5">
            <button type="button" class="btn btn-outline btn-sm" [disabled]="busy()" data-testid="icon-upload-button" (click)="picker.click()">
              <app-icon name="upload" [size]="14" /> {{ shown() ? 'Change icon' : 'Upload icon' }}
            </button>
            @if (removable()) {
              <button type="button" class="btn btn-ghost btn-sm" [disabled]="busy()" (click)="remove()">Remove</button>
            }
          </div>
          <p class="text-xs text-ink-tertiary">PNG, JPEG, WebP or SVG · 256 KB max</p>
        </div>
      }
      <input #picker type="file" class="hidden" [accept]="accept" (change)="pick(picker)" data-testid="icon-file" />
    </div>
  `,
})
export class IconUploadComponent {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);

  readonly kind = input.required<'server' | 'skill'>();
  readonly title = input('');
  readonly iconUrl = input<string | null | undefined>(null);
  /** Slug (server) or name (skill) to upload to; omit to only pick a file. */
  readonly target = input<string | null>(null);
  /** Shows an "Upload icon" button and the accepted formats next to the icon (publish forms). */
  readonly labelled = input(false);

  readonly iconChange = output<string | null>();
  readonly filePicked = output<File | null>();

  protected readonly accept = ICON_TYPES.join(',');
  protected readonly busy = signal(false);
  private readonly preview = signal<string | null>(null);

  protected readonly shown = computed(() => this.preview() ?? this.iconUrl() ?? null);
  /** Only uploaded icons (served by the store) or a pending file can be removed; an external icon URL stays. */
  protected readonly removable = computed(() => !!this.preview() || (this.iconUrl() ?? '').includes('/api/icons/'));

  constructor() {
    inject(DestroyRef).onDestroy(() => this.revoke());
  }

  protected pick(picker: HTMLInputElement): void {
    const file = picker.files?.[0];
    picker.value = '';
    if (!file) return;
    const error = iconFileError(file);
    if (error) {
      this.notify.error(error);
      return;
    }
    const target = this.target();
    if (!target) {
      this.revoke();
      this.preview.set(URL.createObjectURL(file));
      this.filePicked.emit(file);
      return;
    }
    this.run(this.kind() === 'server' ? this.api.setServerIcon(target, file) : this.api.setSkillIcon(target, file), 'Icon updated');
  }

  protected remove(): void {
    const target = this.target();
    if (!target || this.preview()) {
      this.revoke();
      this.filePicked.emit(null);
      return;
    }
    this.run(this.kind() === 'server' ? this.api.deleteServerIcon(target) : this.api.deleteSkillIcon(target), 'Icon removed');
  }

  private run(request: Observable<IconResult>, message: string): void {
    this.busy.set(true);
    request.subscribe({
      next: (r) => {
        this.busy.set(false);
        this.iconChange.emit(r.icon_url);
        this.notify.success(message);
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.notify.error(e instanceof Error ? e.message : 'Could not update the icon');
      },
    });
  }

  private revoke(): void {
    const url = this.preview();
    if (url) URL.revokeObjectURL(url);
    this.preview.set(null);
  }
}
