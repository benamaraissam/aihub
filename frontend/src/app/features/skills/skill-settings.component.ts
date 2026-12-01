import { ChangeDetectionStrategy, Component, computed, inject, input, OnInit, output, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ApiService } from '../../core/api/api.service';
import { SkillDetail } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { splitList } from '../../core/utils/format';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { IconComponent } from '../../shared/icon/icon.component';

/**
 * Settings of a skill (owner, managers, admins): catalogue details, how to change its content (a new version), and
 * deleting it (owner and admins). Name and description come from SKILL.md, so they change with a new version.
 */
@Component({
  selector: 'app-skill-settings',
  imports: [FormsModule, RouterLink, ErrorAlertComponent, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="max-w-3xl space-y-8">
      <form class="space-y-4" (ngSubmit)="save()" data-testid="skill-details-form">
        <h3 class="section-title">Details</h3>
        <div class="grid gap-4 sm:grid-cols-2">
          <div>
            <label class="field-label" for="ks-category">Category</label>
            <select id="ks-category" name="category" class="input-field" [(ngModel)]="category">
              <option value="">None</option>
              @for (c of categories.value() ?? []; track c.slug) {
                <option [value]="c.slug">{{ c.name }}</option>
              }
            </select>
          </div>
          <div>
            <label class="field-label" for="ks-repo">Repository</label>
            <input id="ks-repo" name="repository" class="input-field" placeholder="https://github.com/…" [(ngModel)]="repository" />
          </div>
        </div>
        <div>
          <label class="field-label" for="ks-tags">Tags</label>
          <input id="ks-tags" name="tags" class="input-field" placeholder="pdf, documents" [(ngModel)]="tags" />
          <p class="field-hint">Comma separated</p>
        </div>
        <app-error-alert [error]="error()" />
        <div class="flex justify-end">
          <button type="submit" class="btn btn-gradient btn-sm" data-testid="save-skill" [disabled]="saving()">{{ saving() ? 'Saving…' : 'Save details' }}</button>
        </div>
      </form>

      <section class="space-y-2">
        <h3 class="section-title">Content</h3>
        <div class="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-line-light px-4 py-3 text-sm">
          <span class="text-ink-secondary">
            Instructions, description and files come from <code class="code-inline">SKILL.md</code>. To change them, publish a new version with the same name
            <code class="code-inline">{{ skill().name }}</code> and a higher version number.
          </span>
          <a routerLink="/publish/skill" class="btn btn-outline btn-sm"><app-icon name="upload" [size]="14" /> Publish new version</a>
        </div>
      </section>

      @if (canDelete()) {
        <section class="space-y-3 rounded-xl border border-error-500/40 p-4" aria-labelledby="skill-danger-title">
          <h3 id="skill-danger-title" class="section-title text-error-600 dark:text-error-400">Delete this skill</h3>
          <p class="text-sm text-ink-secondary">
            Removes the skill and all its versions and installs. Agents and servers that load it can no longer find it. This cannot be undone.
          </p>
          <button type="button" class="btn btn-sm border border-error-500 text-error-600 hover:bg-error-500/10 dark:text-error-400" data-testid="delete-skill" [disabled]="deleting()" (click)="remove()">
            <app-icon name="trash-2" [size]="14" /> {{ deleting() ? 'Deleting…' : 'Delete skill' }}
          </button>
        </section>
      }
    </div>
  `,
})
export class SkillSettingsComponent implements OnInit {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);
  private readonly router = inject(Router);

  readonly skill = input.required<SkillDetail>();
  readonly saved = output<SkillDetail>();

  protected readonly categories = rxResource({ stream: () => this.api.categories() });
  protected readonly canDelete = computed(() => this.skill().access === 'owner' || this.skill().access === 'admin');

  protected readonly category = signal('');
  protected readonly repository = signal('');
  protected readonly tags = signal('');
  protected readonly saving = signal(false);
  protected readonly deleting = signal(false);
  protected readonly error = signal<unknown>(null);

  ngOnInit(): void {
    const s = this.skill();
    this.category.set(s.category?.slug ?? '');
    this.repository.set(s.repository_url ?? '');
    this.tags.set(s.tags.join(', '));
  }

  protected save(): void {
    this.saving.set(true);
    this.error.set(null);
    this.api
      .updateSkill(this.skill().name, { category_slug: this.category(), repository_url: this.repository().trim(), tags: splitList(this.tags()) })
      .subscribe({
        next: (s) => {
          this.saving.set(false);
          this.notify.success('Skill details saved');
          this.saved.emit(s);
        },
        error: (e: unknown) => {
          this.saving.set(false);
          this.error.set(e);
        },
      });
  }

  protected remove(): void {
    const s = this.skill();
    if (!window.confirm(`Delete the skill "${s.name}" and all its versions? This cannot be undone.`)) return;
    this.deleting.set(true);
    this.api.deleteSkill(s.name).subscribe({
      next: () => {
        this.notify.success(`${s.name} deleted`);
        void this.router.navigate(['/skills']);
      },
      error: (e: unknown) => {
        this.deleting.set(false);
        this.error.set(e);
      },
    });
  }
}
