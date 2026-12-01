import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { AuthType, EnvVar, PackageRegistry, ServerCreateInput, ToolManifest, TransportType, Visibility } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { json, splitList } from '../../core/utils/format';
import { CodeBlockComponent } from '../../shared/components/code-block.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { PageHeaderComponent } from '../../shared/components/page-header.component';
import { VisibilityPickerComponent } from '../../shared/components/visibility-picker.component';
import { IconComponent } from '../../shared/icon/icon.component';

export const STEPS = ['Identity', 'Distribution', 'Capabilities', 'Authentication', 'Review'] as const;
export const SERVER_NAME_RE = /^[a-z0-9]+(\.[a-z0-9-]+)+\/[a-z0-9][a-z0-9-_.]*$/;

export interface ServerForm {
  name: string;
  title: string;
  summary: string;
  readme: string;
  icon_url: string;
  homepage: string;
  repository_url: string;
  license: string;
  tags: string;
  category_slug: string;
  visibility: Visibility;
  auth_type: AuthType;
  authorization_servers: string;
  scopes_supported: string;
  version: string;
  transport: TransportType;
  registry_type: PackageRegistry;
  package_identifier: string;
  remote_url: string;
  runtime_hint: string;
  run_args: string;
  header_names: string;
  bundled_skills: string;
}

export const DISTRIBUTIONS: { value: PackageRegistry; label: string }[] = [
  { value: 'npm', label: 'npm package — run with npx' },
  { value: 'pypi', label: 'PyPI package — run with uvx' },
  { value: 'oci', label: 'OCI / Docker image' },
  { value: 'nuget', label: 'NuGet package — run with dnx' },
  { value: 'binary', label: 'Binary download' },
  { value: 'remote', label: 'Remote server — Streamable HTTP endpoint' },
];

/** Field-level validation, mirroring the API rules so problems are shown before submitting. */
export function validateServerForm(form: ServerForm): Partial<Record<keyof ServerForm, string>> {
  const isRemote = form.registry_type === 'remote';
  const summary = form.summary.trim();
  const errors: Partial<Record<keyof ServerForm, string>> = {};
  if (!form.name) errors.name = 'Required. Use a reverse-DNS namespace, e.g. io.github.<user>/<server>';
  else if (!SERVER_NAME_RE.test(form.name))
    errors.name = 'Must look like io.github.<user>/<server>: lowercase, a dotted namespace, then “/” and the server name';
  if (form.title.trim().length < 2) errors.title = 'At least 2 characters';
  if (summary.length < 10) errors.summary = `At least 10 characters (${summary.length}/10)`;
  else if (form.summary.length > 500) errors.summary = 'At most 500 characters';
  if (!/^[0-9A-Za-z.\-+]+$/.test(form.version)) errors.version = 'Required, e.g. 1.0.0';
  if (isRemote && !/^https:\/\//.test(form.remote_url)) errors.remote_url = 'Required and must start with https://';
  if (!isRemote && !form.package_identifier.trim()) errors.package_identifier = 'Required, e.g. @acme/mcp-weather or acme-weather';
  if (form.auth_type === 'oauth2' && !form.authorization_servers.trim()) errors.authorization_servers = 'At least one issuer URL is required for OAuth 2.0';
  return errors;
}

const STEP_FIELDS: [keyof ServerForm, string][][] = [
  [
    ['name', 'Registry name'],
    ['title', 'Display title'],
    ['summary', 'Summary'],
  ],
  [
    ['version', 'Version'],
    ['remote_url', 'Remote URL'],
    ['package_identifier', 'Package identifier'],
  ],
  [],
  [['authorization_servers', 'Authorization servers']],
  [],
];

@Component({
  selector: 'app-publish-server-page',
  imports: [FormsModule, PageHeaderComponent, CodeBlockComponent, ErrorAlertComponent, IconComponent, VisibilityPickerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './publish-server.page.html',
})
export class PublishServerPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly notify = inject(NotifyService);

  protected readonly steps = STEPS;
  protected readonly distributions = DISTRIBUTIONS;
  protected readonly step = signal(0);
  protected readonly submitting = signal(false);
  protected readonly submitError = signal<unknown>(null);

  protected readonly form = signal<ServerForm>({
    name: '',
    title: '',
    summary: '',
    readme: '# My server\n\nDescribe what the server does, its tools and how to configure it.',
    icon_url: '',
    homepage: '',
    repository_url: '',
    license: 'MIT',
    tags: '',
    category_slug: '',
    visibility: 'public',
    auth_type: 'none',
    authorization_servers: '',
    scopes_supported: '',
    version: '1.0.0',
    transport: 'stdio',
    registry_type: 'npm',
    package_identifier: '',
    remote_url: '',
    runtime_hint: '',
    run_args: '',
    header_names: '',
    bundled_skills: '',
  });
  protected readonly envVars = signal<EnvVar[]>([]);
  protected readonly tools = signal<ToolManifest[]>([{ name: '', description: '' }]);

  protected readonly categories = rxResource({ stream: () => this.api.categories() });

  protected readonly isRemote = computed(() => this.form().registry_type === 'remote');
  protected readonly errors = computed(() => validateServerForm(this.form()));
  protected readonly stepErrors = computed(() => {
    const errors = this.errors();
    return STEP_FIELDS[this.step()].filter(([key]) => errors[key]).map(([key, label]) => `${label}: ${errors[key]}`);
  });
  protected readonly payload = computed(() => this.buildPayload());
  protected readonly payloadJson = computed(() => json(this.payload()));

  protected set<K extends keyof ServerForm>(key: K, value: ServerForm[K]): void {
    this.form.update((f) => ({ ...f, [key]: value }));
  }

  /** Shows a field error only once the field has content (or for always-required step fields). */
  protected fieldError(key: keyof ServerForm, showWhenEmpty = false): string | undefined {
    const value = this.form()[key];
    return value || showWhenEmpty ? this.errors()[key] : undefined;
  }

  protected next(): void {
    if (this.stepErrors().length === 0 && this.step() < STEPS.length - 1) {
      this.step.update((s) => s + 1);
    }
  }

  protected back(): void {
    this.step.update((s) => Math.max(0, s - 1));
  }

  protected addEnv(): void {
    this.envVars.update((v) => [...v, { name: '', description: '', required: false, secret: false }]);
  }

  protected updateEnv(index: number, patch: Partial<EnvVar>): void {
    this.envVars.update((v) => v.map((x, i) => (i === index ? { ...x, ...patch } : x)));
  }

  protected removeEnv(index: number): void {
    this.envVars.update((v) => v.filter((_, i) => i !== index));
  }

  protected addTool(): void {
    this.tools.update((t) => [...t, { name: '', description: '' }]);
  }

  protected updateTool(index: number, patch: Partial<ToolManifest>): void {
    this.tools.update((t) => t.map((x, i) => (i === index ? { ...x, ...patch } : x)));
  }

  protected removeTool(index: number): void {
    this.tools.update((t) => t.filter((_, i) => i !== index));
  }

  protected submit(): void {
    this.submitting.set(true);
    this.submitError.set(null);
    this.api.createServer(this.payload()).subscribe({
      next: (s) => {
        this.notify.success(s.status === 'approved' ? 'Server published' : 'Submitted for review');
        void this.router.navigate(['/servers', s.slug]);
      },
      error: (e: unknown) => {
        this.submitting.set(false);
        this.submitError.set(e);
      },
    });
  }

  private buildPayload(): ServerCreateInput {
    const f = this.form();
    const isRemote = f.registry_type === 'remote';
    return {
      name: f.name.trim(),
      title: f.title.trim(),
      summary: f.summary.trim(),
      readme: f.readme,
      icon_url: f.icon_url || null,
      homepage: f.homepage || null,
      repository_url: f.repository_url || null,
      license: f.license || null,
      tags: splitList(f.tags),
      category_slug: f.category_slug || null,
      visibility: f.visibility,
      auth_type: f.auth_type,
      oauth_metadata:
        f.auth_type === 'oauth2'
          ? {
              resource: f.remote_url || null,
              authorization_servers: splitList(f.authorization_servers, /[\s,]+/),
              scopes_supported: splitList(f.scopes_supported, /[\s,]+/),
            }
          : null,
      initial_version: {
        version: f.version.trim(),
        transport: isRemote ? (f.transport === 'stdio' ? 'streamable-http' : f.transport) : 'stdio',
        registry_type: f.registry_type,
        package_identifier: isRemote ? null : f.package_identifier.trim() || null,
        remote_url: isRemote ? f.remote_url.trim() || null : null,
        runtime_hint: f.runtime_hint || null,
        run_args: splitList(f.run_args, /\s+/),
        env_vars: this.envVars().filter((e) => e.name),
        headers: isRemote ? splitList(f.header_names).map((name) => ({ name, value: `<${name}>` })) : [],
        tools: this.tools().filter((t) => t.name.trim()),
        resources: [],
        prompts: [],
        bundled_skills: splitList(f.bundled_skills, /[\s,]+/),
      },
    };
  }
}
