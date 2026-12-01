import { ChangeDetectionStrategy, Component, computed, inject, input, OnInit, output, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { ServerDetail } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { splitList } from '../../core/utils/format';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { IconComponent } from '../../shared/icon/icon.component';

/**
 * Settings of a server (owner, managers, admins): its details, and deleting it (owner and admins). Versions, bundled
 * skills, authentication and sharing have their own tabs; this page links to them.
 */
@Component({
  selector: 'app-server-settings',
  imports: [FormsModule, ErrorAlertComponent, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="max-w-3xl space-y-8">
      <form class="space-y-4" (ngSubmit)="save()" data-testid="server-details-form">
        <h3 class="section-title">Details</h3>
        <div class="grid gap-4 sm:grid-cols-2">
          <div>
            <label class="field-label" for="ss-title">Title</label>
            <input id="ss-title" name="title" class="input-field" [(ngModel)]="title" required />
          </div>
          <div>
            <label class="field-label" for="ss-category">Category</label>
            <select id="ss-category" name="category" class="input-field" [(ngModel)]="category">
              <option value="">None</option>
              @for (c of categories.value() ?? []; track c.slug) {
                <option [value]="c.slug">{{ c.name }}</option>
              }
            </select>
          </div>
        </div>
        <div>
          <label class="field-label" for="ss-summary">Summary</label>
          <input id="ss-summary" name="summary" class="input-field" [(ngModel)]="summary" required />
        </div>
        <div>
          <label class="field-label" for="ss-tags">Tags</label>
          <input id="ss-tags" name="tags" class="input-field" placeholder="github, issues" [(ngModel)]="tags" />
          <p class="field-hint">Comma separated</p>
        </div>
        <div class="grid gap-4 sm:grid-cols-3">
          <div>
            <label class="field-label" for="ss-homepage">Homepage</label>
            <input id="ss-homepage" name="homepage" class="input-field" placeholder="https://…" [(ngModel)]="homepage" />
          </div>
          <div>
            <label class="field-label" for="ss-repo">Repository</label>
            <input id="ss-repo" name="repository" class="input-field" placeholder="https://github.com/…" [(ngModel)]="repository" />
          </div>
          <div>
            <label class="field-label" for="ss-license">License</label>
            <input id="ss-license" name="license" class="input-field" placeholder="MIT" [(ngModel)]="license" />
          </div>
        </div>
        <div>
          <label class="field-label" for="ss-readme">README (Markdown)</label>
          <textarea id="ss-readme" name="readme" class="input-field min-h-[12rem] font-mono text-xs" [(ngModel)]="readme"></textarea>
        </div>
        <app-error-alert [error]="error()" />
        <div class="flex justify-end">
          <button type="submit" class="btn btn-gradient btn-sm" data-testid="save-server" [disabled]="saving() || !title().trim() || !summary().trim()">
            {{ saving() ? 'Saving…' : 'Save details' }}
          </button>
        </div>
      </form>

      <section class="space-y-2">
        <h3 class="section-title">Everything else</h3>
        <ul class="divide-y divide-line-light rounded-xl border border-line-light text-sm">
          <li class="flex items-center justify-between gap-3 px-4 py-3">
            <span><b class="text-ink">Version</b> <span class="text-ink-tertiary">· URL, package, changelog</span></span>
            <button type="button" class="btn btn-outline btn-sm" (click)="go.emit('version')">Publish new version</button>
          </li>
          <li class="flex items-center justify-between gap-3 px-4 py-3">
            <span><b class="text-ink">Bundled skills</b> <span class="text-ink-tertiary">· {{ server().latest_version?.bundled_skills?.length ?? 0 }} skills</span></span>
            <button type="button" class="btn btn-outline btn-sm" (click)="go.emit('skills')">Edit skills</button>
          </li>
          <li class="flex items-center justify-between gap-3 px-4 py-3">
            <span><b class="text-ink">Authentication</b> <span class="text-ink-tertiary">· credentials, gateway</span></span>
            <button type="button" class="btn btn-outline btn-sm" (click)="go.emit('auth')">Open</button>
          </li>
          <li class="flex items-center justify-between gap-3 px-4 py-3">
            <span><b class="text-ink">Sharing</b> <span class="text-ink-tertiary">· {{ server().visibility }}, people and teams</span></span>
            <button type="button" class="btn btn-outline btn-sm" (click)="go.emit('sharing')">Open</button>
          </li>
        </ul>
      </section>

      @if (canDelete()) {
        <section class="space-y-3 rounded-xl border border-error-500/40 p-4" aria-labelledby="danger-title">
          <h3 id="danger-title" class="section-title text-error-600 dark:text-error-400">Delete this server</h3>
          <p class="text-sm text-ink-secondary">
            Removes the server, all its versions, reviews and installs, and its gateway URL. Clients using it stop working. This cannot be undone.
          </p>
          <button type="button" class="btn btn-sm border border-error-500 text-error-600 hover:bg-error-500/10 dark:text-error-400" data-testid="delete-server" [disabled]="deleting()" (click)="remove()">
            <app-icon name="trash-2" [size]="14" /> {{ deleting() ? 'Deleting…' : 'Delete server' }}
          </button>
        </section>
      }
    </div>
  `,
})
export class ServerSettingsComponent implements OnInit {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly router = inject(Router);

  readonly server = input.required<ServerDetail>();
  /** Emits the saved server (the parent replaces its copy). */
  readonly saved = output<ServerDetail>();
  /** Asks the parent to open another tab or dialog. */
  readonly go = output<'version' | 'skills' | 'auth' | 'sharing'>();

  protected readonly categories = rxResource({ stream: () => this.api.categories() });
  protected readonly canDelete = computed(() => this.server().access === 'owner' || this.server().access === 'admin');

  protected readonly title = signal('');
  protected readonly summary = signal('');
  protected readonly category = signal('');
  protected readonly tags = signal('');
  protected readonly homepage = signal('');
  protected readonly repository = signal('');
  protected readonly license = signal('');
  protected readonly readme = signal('');
  protected readonly saving = signal(false);
  protected readonly deleting = signal(false);
  protected readonly error = signal<unknown>(null);

  ngOnInit(): void {
    const s = this.server();
    this.title.set(s.title);
    this.summary.set(s.summary);
    this.category.set(s.category?.slug ?? '');
    this.tags.set(s.tags.join(', '));
    this.homepage.set(s.homepage ?? '');
    this.repository.set(s.repository_url ?? '');
    this.license.set(s.license ?? '');
    this.readme.set(s.readme ?? '');
  }

  protected save(): void {
    this.saving.set(true);
    this.error.set(null);
    this.api
      .updateServer(this.server().slug, {
        title: this.title().trim(),
        summary: this.summary().trim(),
        category_slug: this.category(),
        tags: splitList(this.tags()),
        homepage: this.homepage().trim(),
        repository_url: this.repository().trim(),
        license: this.license().trim(),
        readme: this.readme(),
      })
      .subscribe({
        next: (s) => {
          this.saving.set(false);
          this.notify.success('Server details saved');
          this.saved.emit(s);
        },
        error: (e: unknown) => {
          this.saving.set(false);
          this.error.set(e);
        },
      });
  }

  protected remove(): void {
    const s = this.server();
    if (!window.confirm(`Delete "${s.title}"? Its versions, reviews, installs and gateway URL are removed. This cannot be undone.`)) return;
    this.deleting.set(true);
    this.api.deleteServer(s.slug).subscribe({
      next: () => {
        this.notify.success(`${s.title} deleted`);
        void this.router.navigate(['/servers']);
      },
      error: (e: unknown) => {
        this.deleting.set(false);
        this.error.set(e);
      },
    });
  }
}
