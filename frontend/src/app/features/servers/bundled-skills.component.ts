import { ChangeDetectionStrategy, Component, inject, input, output, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { ApiService } from '../../core/api/api.service';
import { NotifyService } from '../../core/services/notify.service';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { SkillCardComponent } from '../../shared/components/skill-card.component';
import { SkillPickerComponent } from '../../shared/components/skill-picker.component';
import { IconComponent } from '../../shared/icon/icon.component';

/**
 * Skills bundled with a server (its latest version), served with its tools on the gateway URL. Owners and managers
 * edit the list in place, without publishing a new version.
 */
@Component({
  selector: 'app-bundled-skills',
  imports: [SkillCardComponent, ErrorAlertComponent, SkillPickerComponent, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (skills.error()) {
      <app-error-alert [error]="skills.error()" [retryable]="true" (retry)="skills.reload()" />
    } @else if (skills.hasValue()) {
      <div class="mb-4 flex flex-wrap items-start justify-between gap-3">
        <div class="min-w-0 space-y-1 text-sm">
          <p class="text-ink-tertiary">Skills the publisher recommends loading alongside this server.</p>
          @if (gatewayUrl(); as url) {
            <p class="text-ink-secondary" data-testid="gateway-skills">
              Served with its tools on <code class="code-inline break-all">{{ url }}</code>: clients with the Skills extension list them (in VS Code as
              <code class="code-inline">/</code> commands), others read them as <code class="code-inline">skill://&lt;name&gt;/SKILL.md</code>.
            </p>
          }
        </div>
        @if (canEdit() && !editing()) {
          <button type="button" class="btn btn-outline btn-sm" data-testid="edit-skills" (click)="startEdit()">
            <app-icon name="sliders-horizontal" [size]="14" /> Edit skills
          </button>
        }
      </div>

      @if (editing()) {
        <div class="card mb-6 space-y-3 p-4" data-testid="skills-editor">
          <label class="field-label" for="bundled-skills-edit">Bundled skills</label>
          <app-skill-picker inputId="bundled-skills-edit" [(names)]="draft" />
          <p class="field-hint">Add or remove skills. The change applies to the current version right away; no new version is published.</p>
          <app-error-alert [error]="error()" />
          <div class="flex justify-end gap-2">
            <button type="button" class="btn btn-ghost btn-sm" [disabled]="saving()" (click)="editing.set(false)">Cancel</button>
            <button type="button" class="btn btn-gradient btn-sm" data-testid="save-skills" [disabled]="saving()" (click)="save()">
              {{ saving() ? 'Saving…' : 'Save' }}
            </button>
          </div>
        </div>
      }

      @if (skills.value().length) {
        <div class="grid gap-4 sm:grid-cols-2">
          @for (s of skills.value(); track s.id) {
            <app-skill-card [skill]="s" />
          }
        </div>
      } @else if (!editing()) {
        <p class="text-sm text-ink-tertiary">
          No published skills are bundled with this server.
          @if (canEdit()) {
            Use <b>Edit skills</b> to add some.
          }
        </p>
      }
    } @else {
      <div class="skeleton h-40"></div>
    }
  `,
})
export class BundledSkillsComponent {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);

  readonly slug = input.required<string>();
  /** The server's gateway URL: its bundled skills are served there too. */
  readonly gatewayUrl = input<string | null>(null);
  /** Owner, managers and admins can edit the list. */
  readonly canEdit = input(false);
  /** Emits the saved names (the parent patches its copy of the latest version). */
  readonly saved = output<string[]>();
  /** Names currently bundled, including ones the caller cannot see (kept when editing). */
  readonly names = input<string[]>([]);

  protected readonly skills = rxResource({ params: () => this.slug(), stream: ({ params }) => this.api.serverSkills(params) });
  protected readonly editing = signal(false);
  protected readonly draft = signal<string[]>([]);
  protected readonly saving = signal(false);
  protected readonly error = signal<unknown>(null);

  protected startEdit(): void {
    const visible = this.skills.hasValue() ? this.skills.value().map((s) => s.name) : [];
    this.draft.set(this.names().length ? [...this.names()] : visible);
    this.error.set(null);
    this.editing.set(true);
  }

  protected save(): void {
    this.saving.set(true);
    this.error.set(null);
    const names = this.draft();
    this.api.setServerSkills(this.slug(), names).subscribe({
      next: (list) => {
        this.saving.set(false);
        this.editing.set(false);
        this.skills.set(list);
        this.saved.emit(names);
        this.notify.success('Bundled skills saved');
      },
      error: (e: unknown) => {
        this.saving.set(false);
        this.error.set(e);
      },
    });
  }
}
