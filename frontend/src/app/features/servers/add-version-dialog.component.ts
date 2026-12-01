import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { ApiService } from '../../core/api/api.service';
import { HeaderDefinition, ServerDetail, ServerVersion } from '../../core/api/models';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { IconComponent } from '../../shared/icon/icon.component';
import { SkillPickerComponent } from '../../shared/components/skill-picker.component';

export interface AddVersionData {
  server: ServerDetail;
}

/** Publishes a new version, copying distribution settings from the latest one. */
@Component({
  selector: 'app-add-version-dialog',
  imports: [FormsModule, MatDialogModule, ErrorAlertComponent, IconComponent, SkillPickerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 mat-dialog-title>New version</h2>
    <mat-dialog-content>
      <p class="mb-4 text-sm text-ink-tertiary">Distribution settings are copied from the latest version; adjust the identifier if it changed.</p>
      <form id="add-version-form" class="space-y-4" (ngSubmit)="submit()">
        <div>
          <label class="field-label" for="nv-version">Version <span class="text-error-500">*</span></label>
          <input id="nv-version" name="version" class="input-field font-mono" placeholder="1.2.0" [ngModel]="version()" (ngModelChange)="version.set($event)" required />
        </div>
        <div>
          <label class="field-label" for="nv-identifier">{{ isRemote ? 'Remote URL' : 'Package identifier' }}</label>
          <input id="nv-identifier" name="identifier" class="input-field font-mono" [ngModel]="identifier()" (ngModelChange)="identifier.set($event)" />
        </div>
        @if (isRemote) {
          <div>
            <label class="field-label" for="nv-headers">Headers the endpoint requires</label>
            <input id="nv-headers" name="headers" class="input-field font-mono" placeholder="X-PAT, X-Organization" data-testid="nv-headers"
              [ngModel]="headerNames()" (ngModelChange)="headerNames.set($event)" />
            <p class="field-hint">Names only, comma separated. Behind the gateway, each user sets them in their MCP client and the gateway forwards them.</p>
          </div>
        }
        <div>
          <label class="field-label" for="nv-skills">Bundled skills</label>
          <app-skill-picker inputId="nv-skills" data-testid="nv-skills" [(names)]="skills" />
          <p class="field-hint">Search the published skills. They are served with the tools on the server's gateway URL.</p>
        </div>
        <div>
          <label class="field-label" for="nv-changelog">Changelog</label>
          <textarea id="nv-changelog" name="changelog" class="input-field" [ngModel]="changelog()" (ngModelChange)="changelog.set($event)"></textarea>
        </div>
        <app-error-alert [error]="error()" />
      </form>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button type="button" class="btn btn-ghost" mat-dialog-close>Cancel</button>
      <button type="submit" form="add-version-form" class="btn btn-gradient" [disabled]="!version().trim() || saving()">
        <app-icon name="download" [size]="16" /> {{ saving() ? 'Publishing…' : 'Publish' }}
      </button>
    </mat-dialog-actions>
  `,
})
export class AddVersionDialogComponent {
  private readonly api = inject(ApiService);
  private readonly ref = inject(MatDialogRef<AddVersionDialogComponent, ServerVersion>);
  private readonly data = inject<AddVersionData>(MAT_DIALOG_DATA);

  private readonly base = this.data.server.latest_version;
  protected readonly isRemote = this.base?.registry_type === 'remote';
  protected readonly version = signal('');
  protected readonly changelog = signal('');
  protected readonly identifier = signal(this.base?.package_identifier ?? this.base?.remote_url ?? '');
  protected readonly headerNames = signal((this.base?.headers ?? []).map((h) => h.name).join(', '));
  protected readonly skills = signal<string[]>([...(this.base?.bundled_skills ?? [])]);
  protected readonly saving = signal(false);
  protected readonly error = signal<unknown>(null);

  submit(): void {
    const base = this.base;
    if (!base || !this.version().trim()) {
      this.error.set(base ? 'Version is required' : 'This server has no version to copy settings from.');
      return;
    }
    this.saving.set(true);
    this.error.set(null);
    const identifier = this.identifier().trim() || null;
    this.api
      .addServerVersion(this.data.server.slug, {
        version: this.version().trim(),
        changelog: this.changelog().trim() || null,
        transport: base.transport,
        registry_type: base.registry_type,
        package_identifier: this.isRemote ? null : identifier,
        remote_url: this.isRemote ? identifier : null,
        runtime_hint: base.runtime_hint,
        run_args: base.run_args,
        env_vars: base.env_vars,
        headers: this.isRemote ? headersFrom(this.headerNames(), base.headers) : base.headers,
        tools: base.tools,
        resources: base.resources,
        prompts: base.prompts,
        bundled_skills: this.skills(),
      })
      .subscribe({
        next: (v) => this.ref.close(v),
        error: (e: unknown) => {
          this.saving.set(false);
          this.error.set(e);
        },
      });
  }
}

/** "X-PAT, X-Organization" → header definitions, keeping what the previous version said about names it already had. */
export function headersFrom(text: string, previous: HeaderDefinition[]): HeaderDefinition[] {
  const names = [...new Set(text.split(/[\s,;]+/).map((n) => n.trim()).filter((n) => n.length > 0))];
  return names.map((name) => previous.find((h) => h.name.toLowerCase() === name.toLowerCase()) ?? { name, value: `<${name}>`, description: null, secret: true });
}
