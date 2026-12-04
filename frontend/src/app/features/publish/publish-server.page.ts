import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { EnvVar, PackageRegistry, ServerCreateInput, ToolManifest, TransportType, Visibility } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { json, splitList } from '../../core/utils/format';
import { CodeBlockComponent } from '../../shared/components/code-block.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { PageHeaderComponent } from '../../shared/components/page-header.component';
import { IconComponent } from '../../shared/icon/icon.component';
import { IconUploadComponent } from '../../shared/components/icon-upload.component';
import { SkillPickerComponent } from '../../shared/components/skill-picker.component';

export const STEPS = ['Connection', 'Details', 'Tools', 'Review'] as const;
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
  version: string;
  transport: TransportType;
  registry_type: PackageRegistry;
  package_identifier: string;
  remote_url: string;
  runtime_hint: string;
  run_args: string;
  header_names: string;
  bundled_skills: string[];
}

/** Package registries for servers that clients run locally (the remote kind is chosen separately). */
export const PACKAGE_REGISTRIES: { value: Exclude<PackageRegistry, 'remote'>; label: string; runner: string; placeholder: string }[] = [
  { value: 'npm', label: 'npm', runner: 'npx', placeholder: '@acme/mcp-weather' },
  { value: 'pypi', label: 'PyPI', runner: 'uvx', placeholder: 'acme-weather' },
  { value: 'oci', label: 'Docker / OCI', runner: 'docker', placeholder: 'ghcr.io/acme/weather:1.0' },
  { value: 'nuget', label: 'NuGet', runner: 'dnx', placeholder: 'Acme.Mcp.Weather' },
  { value: 'binary', label: 'Binary', runner: 'download', placeholder: 'https://example.com/weather-mcp.tar.gz' },
];

/** Namespace used until the store answers (`Store:Organization`). */
export const DEFAULT_SERVER_NAMESPACE = 'io.my-organization.mcp';

/** Suggested registry name from the store's organization and the title: io.<organization>.mcp/<title>. */
export function suggestServerName(namespace: string | null | undefined, title: string): string {
  const server = title
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '');
  return server ? `${namespace || DEFAULT_SERVER_NAMESPACE}/${server}` : '';
}

/** Same rule as the API: https, or http on a loopback host (a server running on this machine). */
export function isSecureRemote(url: string): boolean {
  let parsed: URL;
  try {
    parsed = new URL(url);
  } catch {
    return false;
  }
  if (parsed.protocol === 'https:') return true;
  return parsed.protocol === 'http:' && ['127.0.0.1', 'localhost', '[::1]'].includes(parsed.hostname.toLowerCase());
}

/** Field-level validation, mirroring the API rules so problems are shown before submitting. */
export function validateServerForm(form: ServerForm): Partial<Record<keyof ServerForm, string>> {
  const isRemote = form.registry_type === 'remote';
  const summary = form.summary.trim();
  const errors: Partial<Record<keyof ServerForm, string>> = {};
  if (!form.name) errors.name = 'Required. Use a reverse-DNS namespace, e.g. io.<organization>.mcp/<server>';
  else if (!SERVER_NAME_RE.test(form.name))
    errors.name = 'Must look like io.<organization>.mcp/<server>: lowercase, a dotted namespace, then “/” and the server name';
  if (form.title.trim().length < 2) errors.title = 'At least 2 characters';
  if (summary.length < 10) errors.summary = `At least 10 characters (${summary.length}/10)`;
  else if (form.summary.length > 500) errors.summary = 'At most 500 characters';
  if (!/^[0-9A-Za-z.\-+]+$/.test(form.version)) errors.version = 'Required, e.g. 1.0.0';
  if (isRemote && !isSecureRemote(form.remote_url))
    errors.remote_url = 'Required and must start with https:// (http:// only on 127.0.0.1 or localhost, for local servers)';
  if (!isRemote && !form.package_identifier.trim()) errors.package_identifier = 'Required, e.g. @acme/mcp-weather or acme-weather';
  return errors;
}

const STEP_FIELDS: [keyof ServerForm, string][][] = [
  [
    ['remote_url', 'Endpoint URL'],
    ['package_identifier', 'Package'],
    ['version', 'Version'],
  ],
  [
    ['title', 'Title'],
    ['name', 'Registry name'],
    ['summary', 'Summary'],
  ],
  [],
  [],
];

@Component({
  selector: 'app-publish-server-page',
  imports: [FormsModule, PageHeaderComponent, CodeBlockComponent, ErrorAlertComponent, IconComponent, IconUploadComponent, SkillPickerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './publish-server.page.html',
})
export class PublishServerPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly notify = inject(NotifyService);

  protected readonly steps = STEPS;
  protected readonly registries = PACKAGE_REGISTRIES;
  protected readonly step = signal(0);
  /** Once the user edits the registry name it is no longer derived from the title. */
  private readonly nameTouched = signal(false);
  protected readonly submitting = signal(false);
  protected readonly submitError = signal<unknown>(null);
  protected readonly iconFile = signal<File | null>(null);

  protected readonly form = signal<ServerForm>({
    name: '',
    title: '',
    summary: '',
    readme: '',
    icon_url: '',
    homepage: '',
    repository_url: '',
    license: 'MIT',
    tags: '',
    category_slug: '',
    visibility: 'public',
    version: '1.0.0',
    transport: 'streamable-http',
    registry_type: 'remote',
    package_identifier: '',
    remote_url: '',
    runtime_hint: '',
    run_args: '',
    header_names: '',
    bundled_skills: [],
  });
  protected readonly envVars = signal<EnvVar[]>([]);
  protected readonly tools = signal<ToolManifest[]>([]);

  protected readonly categories = rxResource({ stream: () => this.api.categories() });
  private readonly storeInfo = rxResource({ stream: () => this.api.storeInfo() });
  /** `io.<organization>.mcp`: suggested names live in the organization's namespace. */
  protected readonly namespace = computed(() => (this.storeInfo.hasValue() ? this.storeInfo.value().server_namespace : DEFAULT_SERVER_NAMESPACE));

  protected readonly isRemote = computed(() => this.form().registry_type === 'remote');
  protected readonly registry = computed(() => PACKAGE_REGISTRIES.find((r) => r.value === this.form().registry_type) ?? PACKAGE_REGISTRIES[0]);
  /** What the API derives for a package: a secret variable makes it an API key server. */
  protected readonly packageAuth = computed(() => (this.envVars().some((e) => e.name && e.secret) ? 'API key (secret variable)' : 'None'));
  protected readonly categoryName = computed(() => {
    const slug = this.form().category_slug;
    return (this.categories.hasValue() ? this.categories.value() : []).find((c) => c.slug === slug)?.name ?? '';
  });
  protected readonly declaredTools = computed(() => this.tools().filter((t) => t.name.trim()));
  protected readonly errors = computed(() => validateServerForm(this.form()));
  protected readonly stepErrors = computed(() => this.errorsOf(this.step()));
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

  protected setTitle(title: string): void {
    this.set('title', title);
    if (!this.nameTouched()) {
      this.set('name', suggestServerName(this.namespace(), title));
    }
  }

  protected setName(name: string): void {
    this.nameTouched.set(true);
    this.set('name', name.toLowerCase());
  }

  /** Remote endpoint or locally-run package. */
  protected setKind(kind: 'remote' | 'package'): void {
    if (kind === 'remote') {
      this.form.update((f) => ({ ...f, registry_type: 'remote', transport: f.transport === 'stdio' ? 'streamable-http' : f.transport }));
    } else if (this.isRemote()) {
      this.form.update((f) => ({ ...f, registry_type: 'npm', transport: 'stdio' }));
    }
  }

  /** A step can be opened once every step before it is valid. */
  protected canOpen(index: number): boolean {
    return Array.from({ length: index }, (_, i) => i).every((i) => this.errorsOf(i).length === 0);
  }

  protected goTo(index: number): void {
    if (this.canOpen(index)) {
      this.step.set(index);
    }
  }

  protected next(): void {
    if (this.stepErrors().length === 0 && this.step() < STEPS.length - 1) {
      this.step.update((s) => s + 1);
    }
  }

  private errorsOf(step: number): string[] {
    const errors = this.errors();
    return STEP_FIELDS[step].filter(([key]) => errors[key]).map(([key, label]) => `${label}: ${errors[key]}`);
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
        const icon = this.iconFile();
        if (!icon) {
          void this.router.navigate(['/servers', s.slug]);
          return;
        }
        this.api.setServerIcon(s.slug, icon).subscribe({
          next: () => void this.router.navigate(['/servers', s.slug]),
          error: (e: unknown) => {
            this.notify.error(`Published, but the icon was not saved: ${e instanceof Error ? e.message : 'upload failed'}`);
            void this.router.navigate(['/servers', s.slug]);
          },
        });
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
        bundled_skills: f.bundled_skills,
      },
    };
  }
}
