import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { ApiService } from '../../core/api/api.service';
import { DevOpsSkillCandidate, SkillDetail, Visibility } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { IconComponent } from '../../shared/icon/icon.component';

const RETURN_PATH = '/publish/skill?source=devops';

/**
 * Skills from Azure DevOps: connect (Microsoft Entra OAuth, or a PAT as fallback), pick organization / project /
 * repository / branch, find folders with a SKILL.md and import them, optionally kept up to date on every push.
 */
@Component({
  selector: 'app-devops-import',
  imports: [FormsModule, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="space-y-5 text-sm">
      @if (returnError(); as e) {
        <div class="alert alert-error" role="alert"><span><b>Azure DevOps sign-in failed:</b> {{ e }}</span></div>
      }
      @if (status.error(); as e) {
        <div class="alert alert-error"><span>{{ e.message }}</span></div>
      } @else if (status.value(); as st) {
        @if (!st.connected) {
          <section class="card space-y-4 p-5" aria-label="Connect Azure DevOps" data-testid="devops-connect">
            <div class="flex items-center gap-3">
              <span class="flex h-9 w-9 items-center justify-center rounded-lg bg-surface-hover"><app-icon name="cloud" [size]="18" /></span>
              <div>
                <h3 class="font-semibold text-ink">Connect Azure DevOps</h3>
                <p class="text-ink-tertiary">Browse your repositories and import the folders that contain a SKILL.md.</p>
              </div>
            </div>
            @if (st.oauth_available) {
              <button type="button" class="btn btn-gradient" [disabled]="busy()" (click)="signIn()" data-testid="devops-oauth">
                <app-icon name="log-in" [size]="16" /> Connect with Microsoft
              </button>
            } @else {
              <p class="text-xs text-ink-tertiary">Microsoft sign-in for Azure DevOps is not configured on this store; use a personal access token.</p>
            }
            <details class="rounded-lg border border-line-light p-3" [open]="!st.oauth_available">
              <summary class="cursor-pointer font-medium text-ink">Use a personal access token</summary>
              <div class="mt-3 grid gap-3 sm:grid-cols-2">
                <div>
                  <label class="field-label" for="pat-org">Organization</label>
                  <input id="pat-org" class="input-field" placeholder="contoso" [ngModel]="patOrg()" (ngModelChange)="patOrg.set($event)" data-testid="pat-org" />
                  <p class="field-hint break-all">dev.azure.com/<b>organization</b></p>
                </div>
                <div>
                  <label class="field-label" for="pat-token">Token</label>
                  <input id="pat-token" type="password" autocomplete="off" class="input-field" [ngModel]="patToken()" (ngModelChange)="patToken.set($event)" data-testid="pat-token" />
                  <p class="field-hint">Scope: Code (Read). Stored encrypted.</p>
                </div>
              </div>
              <button type="button" class="btn btn-outline btn-sm mt-3" [disabled]="busy() || !patOrg().trim() || !patToken().trim()" (click)="savePat()">Connect</button>
            </details>
          </section>
        } @else {
          <div class="flex flex-wrap items-center gap-2 rounded-lg border border-line-light px-3 py-2" data-testid="devops-connected">
            <app-icon name="circle-check" [size]="16" class="text-success-600" />
            <span class="text-ink">Connected to Azure DevOps{{ st.account_name ? ' as ' + st.account_name : '' }}</span>
            <span class="badge badge-outline">{{ st.kind === 'pat' ? 'PAT · ' + st.organization : 'Microsoft' }}</span>
            <button type="button" class="btn btn-ghost btn-sm ml-auto" (click)="disconnect()">Disconnect</button>
          </div>

          <div class="grid gap-3 sm:grid-cols-2">
            <div>
              <label class="field-label" for="ado-org">Organization</label>
              <select id="ado-org" class="input-field" [ngModel]="org()" (ngModelChange)="selectOrg($event)">
                <option value="" disabled>{{ organizations.isLoading() ? 'Loading…' : 'Choose…' }}</option>
                @for (o of organizations.value() ?? []; track o) {
                  <option [value]="o">{{ o }}</option>
                }
              </select>
            </div>
            <div>
              <label class="field-label" for="ado-project">Project</label>
              <select id="ado-project" class="input-field" [ngModel]="project()" (ngModelChange)="selectProject($event)" [disabled]="!org()">
                <option value="" disabled>{{ projects.isLoading() ? 'Loading…' : 'Choose…' }}</option>
                @for (p of projects.value() ?? []; track p.id) {
                  <option [value]="p.name">{{ p.name }}</option>
                }
              </select>
            </div>
            <div>
              <label class="field-label" for="ado-repo">Repository</label>
              <select id="ado-repo" class="input-field" [ngModel]="repoId()" (ngModelChange)="selectRepo($event)" [disabled]="!project()">
                <option value="" disabled>{{ repositories.isLoading() ? 'Loading…' : 'Choose…' }}</option>
                @for (r of repositories.value() ?? []; track r.id) {
                  <option [value]="r.id">{{ r.name }}</option>
                }
              </select>
            </div>
            <div>
              <label class="field-label" for="ado-branch">Branch</label>
              <select id="ado-branch" class="input-field" [ngModel]="branch()" (ngModelChange)="branch.set($event); candidates.set(null)" [disabled]="!repoId()">
                <option value="" disabled>{{ branches.isLoading() ? 'Loading…' : 'Choose…' }}</option>
                @for (b of branches.value() ?? []; track b) {
                  <option [value]="b">{{ b }}</option>
                }
              </select>
            </div>
          </div>
          @for (e of [organizations.error(), projects.error(), repositories.error(), branches.error()]; track $index) {
            @if (e) {
              <div class="alert alert-error"><span>{{ e.message }}</span></div>
            }
          }

          <div class="flex flex-wrap items-center gap-3">
            <button type="button" class="btn btn-outline btn-sm" [disabled]="busy() || !branch()" (click)="scan()" data-testid="devops-scan">
              <app-icon name="search" [size]="14" /> Find skills
            </button>
            <label class="flex items-center gap-2">
              <input type="checkbox" [ngModel]="autoUpdate()" (ngModelChange)="autoUpdate.set($event)" data-testid="auto-update" />
              Publish a new version automatically when the folder changes
            </label>
          </div>

          @if (candidates(); as list) {
            <ul class="divide-y divide-line-light rounded-xl border border-line-light" data-testid="devops-candidates">
              @for (c of list; track c.path) {
                <li class="flex items-start gap-3 p-3">
                  <app-icon name="sparkles" [size]="16" class="mt-0.5 text-ink-tertiary" />
                  <div class="min-w-0 flex-1">
                    <div class="flex flex-wrap items-center gap-2">
                      <span class="font-mono font-medium text-ink">{{ c.name ?? c.path }}</span>
                      <span class="font-mono text-xs text-ink-tertiary">{{ c.path }}</span>
                      @if (c.synced_from_here) {
                        <span class="badge badge-success">synchronised</span>
                      } @else if (c.existing_skill) {
                        <span class="badge badge-outline">exists in the store</span>
                      }
                    </div>
                    @if (c.error) {
                      <p class="text-xs text-danger-600">{{ c.error }}</p>
                    } @else {
                      <p class="line-clamp-2 text-xs text-ink-tertiary">{{ c.description }}</p>
                    }
                  </div>
                  <button type="button" class="btn btn-sm shrink-0" [class.btn-gradient]="!c.existing_skill" [class.btn-outline]="!!c.existing_skill"
                    [disabled]="busy() || !!c.error" (click)="importSkill(c)" [attr.data-testid]="'import-' + (c.name ?? c.path)">
                    {{ c.synced_from_here ? 'Re-import' : c.existing_skill ? 'Publish new version' : 'Import' }}
                  </button>
                </li>
              } @empty {
                <li class="p-4 text-ink-tertiary">No SKILL.md found on this branch.</li>
              }
            </ul>
          }
        }
      } @else {
        <div class="skeleton h-40" aria-busy="true"></div>
      }
    </div>
  `,
})
export class DevOpsImportComponent {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);

  readonly visibility = input<Visibility>('public');
  readonly categorySlug = input<string | null>(null);
  readonly tags = input<string[]>([]);
  /** Error passed back by the OAuth callback (`?devops_error=`). */
  readonly returnError = input<string | null>(null);
  readonly imported = output<SkillDetail>();

  protected readonly busy = signal(false);
  protected readonly patOrg = signal('');
  protected readonly patToken = signal('');
  protected readonly org = signal('');
  protected readonly project = signal('');
  protected readonly repoId = signal('');
  protected readonly branch = signal('');
  protected readonly autoUpdate = signal(true);
  protected readonly candidates = signal<DevOpsSkillCandidate[] | null>(null);

  protected readonly status = rxResource({ stream: () => this.api.devOpsStatus() });
  private readonly connected = computed(() => !!this.status.value()?.connected);

  protected readonly organizations = rxResource({
    params: () => (this.connected() ? true : undefined),
    stream: () => this.api.devOpsOrganizations(),
  });
  protected readonly projects = rxResource({
    params: () => (this.connected() && this.org() ? this.org() : undefined),
    stream: ({ params }) => this.api.devOpsProjects(params),
  });
  protected readonly repositories = rxResource({
    params: () => (this.org() && this.project() ? { org: this.org(), project: this.project() } : undefined),
    stream: ({ params }) => this.api.devOpsRepositories(params.org, params.project),
  });
  protected readonly branches = rxResource({
    params: () => (this.repoId() ? { org: this.org(), project: this.project(), repo: this.repoId() } : undefined),
    stream: ({ params }) => this.api.devOpsBranches(params.org, params.project, params.repo),
  });

  constructor() {
    effect(() => {
      const orgs = this.organizations.value();
      if (orgs?.length && !this.org()) this.org.set(orgs[0]);
    });
    effect(() => {
      const projects = this.projects.value();
      if (projects?.length === 1 && !this.project()) this.project.set(projects[0].name);
    });
    effect(() => {
      const branches = this.branches.value();
      if (!branches?.length || this.branch()) return;
      const preferred = this.repositories.value()?.find((r) => r.id === this.repoId())?.default_branch;
      this.branch.set(preferred && branches.includes(preferred) ? preferred : branches[0]);
    });
  }

  protected selectOrg(org: string): void {
    this.org.set(org);
    this.selectProject('');
  }

  protected selectProject(project: string): void {
    this.project.set(project);
    this.selectRepo('');
  }

  protected selectRepo(repoId: string): void {
    this.repoId.set(repoId);
    this.branch.set('');
    this.candidates.set(null);
  }

  protected signIn(): void {
    this.run(this.api.devOpsAuthorizeUrl(RETURN_PATH), (r) => window.location.assign(r.authorization_url));
  }

  protected savePat(): void {
    this.run(this.api.devOpsPat(this.patOrg().trim(), this.patToken().trim()), (st) => {
      this.patToken.set('');
      this.status.set(st);
      this.notify.success('Azure DevOps connected');
    });
  }

  protected disconnect(): void {
    this.run(this.api.devOpsDisconnect(), () => {
      this.org.set('');
      this.selectProject('');
      this.status.reload();
    });
  }

  protected scan(): void {
    this.candidates.set(null);
    this.run(this.api.devOpsScan(this.org(), this.project(), this.repoId(), this.branch()), (list) => this.candidates.set(list));
  }

  protected importSkill(c: DevOpsSkillCandidate): void {
    this.run(
      this.api.devOpsImport({
        organization: this.org(),
        project: this.project(),
        repository_id: this.repoId(),
        branch: this.branch(),
        path: c.path,
        auto_update: this.autoUpdate(),
        visibility: this.visibility(),
        category_slug: this.categorySlug(),
        tags: this.tags(),
      }),
      (skill) => this.imported.emit(skill),
    );
  }

  private run<T>(request: Observable<T>, next: (value: T) => void): void {
    this.busy.set(true);
    request.subscribe({
      next: (value) => {
        this.busy.set(false);
        next(value);
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.notify.error(e instanceof Error ? e.message : 'Azure DevOps request failed');
      },
    });
  }
}
