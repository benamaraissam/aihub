import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { ApiService } from '../../core/api/api.service';
import { CatalogKind, Share, ShareRole, Team, User, Visibility } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { AvatarComponent } from './avatar.component';
import { VisibilityPickerComponent } from './visibility-picker.component';
import { IconComponent } from '../icon/icon.component';

type Candidate = { kind: 'user'; user: User } | { kind: 'team'; team: Team };

/**
 * Visibility and access of a server or skill: public/private switch, and shares with users or teams as read-only
 * (`viewer`) or management (`manager`). Shown to managers, the owner and admins.
 */
@Component({
  selector: 'app-sharing-panel',
  imports: [FormsModule, IconComponent, AvatarComponent, VisibilityPickerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="space-y-6" aria-label="Sharing">
      <div>
        <h3 class="section-title mb-2">Visibility</h3>
        <app-visibility-picker [value]="visibility()" [disabled]="savingVisibility()" (valueChange)="changeVisibility($event)" />
        @if (visibility() === 'public') {
          <p class="field-hint mt-2">Making an entry public sends it to moderation unless you are an admin.</p>
        }
      </div>

      <div>
        <h3 class="section-title mb-2">Shared with</h3>
        <div class="flex flex-col gap-2 sm:flex-row">
          <div class="relative min-w-0 flex-1">
            <app-icon name="search" [size]="14" class="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-ink-muted" />
            <label for="share-search" class="sr-only">Add people or teams</label>
            <input
              id="share-search"
              type="search"
              class="input-field h-9 pl-8"
              placeholder="Add people or teams…"
              autocomplete="off"
              data-testid="share-search"
              [ngModel]="query()"
              (ngModelChange)="query.set($event)"
            />
            @if (candidates().length) {
              <ul class="card absolute z-10 mt-1 max-h-64 w-full overflow-auto p-1 shadow-lg" role="listbox">
                @for (c of candidates(); track c.kind === 'user' ? 'u' + c.user.id : 't' + c.team.id) {
                  <li>
                    <button type="button" class="flex w-full items-center gap-2 rounded-md px-2 py-1.5 text-left text-sm hover:bg-surface-hover" (click)="add(c)">
                      @if (c.kind === 'user') {
                        <app-avatar [name]="c.user.display_name || c.user.username" [size]="20" />
                        <span class="min-w-0 truncate text-ink">{{ c.user.display_name || c.user.username }}</span>
                        <span class="ml-auto truncate text-xs text-ink-tertiary">{{ c.user.email || c.user.username }}</span>
                      } @else {
                        <span class="flex h-5 w-5 items-center justify-center rounded bg-surface-hover"><app-icon name="users" [size]="12" /></span>
                        <span class="min-w-0 truncate text-ink">{{ c.team.name }}</span>
                        <span class="ml-auto text-xs text-ink-tertiary">team · {{ c.team.member_count }} members</span>
                      }
                    </button>
                  </li>
                }
              </ul>
            }
          </div>
          <label class="sr-only" for="share-role">Role for new shares</label>
          <select id="share-role" class="input-field h-9 sm:w-44" [ngModel]="newRole()" (ngModelChange)="newRole.set($event)">
            <option value="viewer">Read-only</option>
            <option value="manager">Can manage</option>
          </select>
        </div>

        <ul class="mt-3 divide-y divide-line-light rounded-xl border border-line-light">
          @for (s of shares.value() ?? []; track s.id) {
            <li class="flex items-center gap-3 px-3 py-2.5" data-testid="share-row">
              @if (s.user; as u) {
                <app-avatar [name]="u.display_name || u.username" [size]="24" />
                <div class="min-w-0 flex-1">
                  <div class="truncate text-sm font-medium text-ink">{{ u.display_name || u.username }}</div>
                  <div class="truncate text-xs text-ink-tertiary">{{ u.email || u.username }}</div>
                </div>
              } @else if (s.team; as t) {
                <span class="flex h-6 w-6 items-center justify-center rounded-md bg-surface-hover"><app-icon name="users" [size]="14" /></span>
                <div class="min-w-0 flex-1">
                  <div class="truncate text-sm font-medium text-ink">{{ t.name }}</div>
                  <div class="text-xs text-ink-tertiary">Team · {{ t.member_count }} members</div>
                </div>
              }
              <label class="sr-only" [for]="'role-' + s.id">Role</label>
              <select [id]="'role-' + s.id" class="input-field h-8 w-36 text-xs" [ngModel]="s.role" (ngModelChange)="setRole(s, $event)">
                <option value="viewer">Read-only</option>
                <option value="manager">Can manage</option>
              </select>
              <button type="button" class="btn btn-ghost btn-icon btn-sm" [attr.aria-label]="'Remove access'" (click)="remove(s)">
                <app-icon name="x" [size]="14" />
              </button>
            </li>
          } @empty {
            <li class="px-3 py-4 text-sm text-ink-tertiary">
              @if (shares.isLoading()) {
                Loading…
              } @else {
                Not shared with anyone yet. Admins can always see it.
              }
            </li>
          }
        </ul>
      </div>
    </section>
  `,
})
export class SharingPanelComponent {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);

  readonly kind = input.required<CatalogKind>();
  /** Slug (servers) or name (skills). */
  readonly target = input.required<string>();
  readonly visibility = input.required<Visibility>();
  /** Emits after the visibility was saved (the parent reloads the entry). */
  readonly changed = output<void>();

  protected readonly query = signal('');
  protected readonly newRole = signal<ShareRole>('viewer');
  protected readonly savingVisibility = signal(false);

  protected readonly shares = rxResource({
    params: () => ({ kind: this.kind(), target: this.target() }),
    stream: ({ params }) => this.api.shares(params.kind, params.target),
  });

  private readonly teams = rxResource({ stream: () => this.api.teams() });
  private readonly users = rxResource({
    params: () => this.debounced(),
    stream: ({ params }) => this.api.searchUsers(params),
  });
  private readonly debounced = signal('');

  protected readonly candidates = computed<Candidate[]>(() => {
    const q = this.query().trim().toLowerCase();
    if (!q) return [];
    const taken = new Set((this.shares.value() ?? []).map((s) => s.user?.id ?? s.team?.id));
    const teams = (this.teams.value() ?? [])
      .filter((t) => !taken.has(t.id) && (t.name.toLowerCase().includes(q) || t.slug.includes(q)))
      .map((team) => ({ kind: 'team' as const, team }));
    const users = (this.users.value() ?? []).filter((u) => !taken.has(u.id)).map((user) => ({ kind: 'user' as const, user }));
    return [...teams, ...users].slice(0, 12);
  });

  constructor() {
    effect((onCleanup) => {
      const q = this.query().trim();
      const handle = setTimeout(() => this.debounced.set(q), 200);
      onCleanup(() => clearTimeout(handle));
    });
  }

  protected add(c: Candidate): void {
    const body = c.kind === 'user' ? { user_id: c.user.id, role: this.newRole() } : { team_id: c.team.id, role: this.newRole() };
    this.api.share(this.kind(), this.target(), body).subscribe({
      next: () => {
        this.query.set('');
        this.shares.reload();
        this.notify.success(`Shared with ${c.kind === 'user' ? c.user.display_name || c.user.username : c.team.name}`);
      },
      error: (e: unknown) => this.notify.error(e instanceof Error ? e.message : 'Could not share'),
    });
  }

  protected setRole(share: Share, role: ShareRole): void {
    const body = share.user ? { user_id: share.user.id, role } : { team_id: share.team!.id, role };
    this.api.share(this.kind(), this.target(), body).subscribe({
      next: () => this.shares.reload(),
      error: (e: unknown) => this.notify.error(e instanceof Error ? e.message : 'Could not change the role'),
    });
  }

  protected remove(share: Share): void {
    this.api.unshare(this.kind(), this.target(), share.id).subscribe({
      next: () => this.shares.reload(),
      error: (e: unknown) => this.notify.error(e instanceof Error ? e.message : 'Could not remove access'),
    });
  }

  protected changeVisibility(visibility: Visibility): void {
    if (visibility === this.visibility()) return;
    this.savingVisibility.set(true);
    const request: Observable<unknown> =
      this.kind() === 'servers' ? this.api.updateServer(this.target(), { visibility }) : this.api.updateSkill(this.target(), { visibility });
    request.subscribe({
      next: () => {
        this.savingVisibility.set(false);
        this.notify.success(visibility === 'private' ? 'Now private' : 'Now public');
        this.changed.emit();
      },
      error: (e: unknown) => {
        this.savingVisibility.set(false);
        this.notify.error(e instanceof Error ? e.message : 'Could not change the visibility');
      },
    });
  }
}
