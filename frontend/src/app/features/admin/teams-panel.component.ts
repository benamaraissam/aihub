import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { of } from 'rxjs';
import { ApiService } from '../../core/api/api.service';
import { Team, User } from '../../core/api/models';
import { NotifyService } from '../../core/services/notify.service';
import { AvatarComponent } from '../../shared/components/avatar.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { IconComponent } from '../../shared/icon/icon.component';

/** Admin: store-managed teams and their members (servers and skills can be shared with a team). */
@Component({
  selector: 'app-teams-panel',
  imports: [FormsModule, IconComponent, AvatarComponent, ErrorAlertComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="grid gap-4 lg:grid-cols-[320px_minmax(0,1fr)]">
      <div class="space-y-3">
        <form class="card space-y-2 p-3" (ngSubmit)="create()">
          <label class="field-label" for="team-name">New team</label>
          <input id="team-name" name="name" class="input-field h-9" placeholder="Platform engineering" [ngModel]="newName()" (ngModelChange)="newName.set($event)" data-testid="team-name" />
          <input name="description" class="input-field h-9" placeholder="Description (optional)" [ngModel]="newDescription()" (ngModelChange)="newDescription.set($event)" aria-label="Description" />
          <button type="submit" class="btn btn-primary btn-sm w-full" [disabled]="!newName().trim()"><app-icon name="plus" [size]="14" /> Create team</button>
        </form>

        @if (teams.error()) {
          <app-error-alert heading="Could not load teams" [error]="teams.error()" [retryable]="true" (retry)="teams.reload()" />
        }
        <ul class="card divide-y divide-line-light" aria-label="Teams">
          @for (t of teams.value() ?? []; track t.id) {
            <li>
              <button type="button" class="flex w-full items-center gap-3 px-3 py-2.5 text-left hover:bg-surface-hover" [class.is-active]="selectedId() === t.id" (click)="selectedId.set(t.id)">
                <span class="flex h-7 w-7 items-center justify-center rounded-md bg-surface-hover"><app-icon name="users" [size]="14" /></span>
                <span class="min-w-0 flex-1">
                  <span class="block truncate text-sm font-medium text-ink">{{ t.name }}</span>
                  <span class="block truncate text-xs text-ink-tertiary">{{ t.member_count }} members</span>
                </span>
              </button>
            </li>
          } @empty {
            <li class="px-3 py-4 text-sm text-ink-tertiary">No teams yet.</li>
          }
        </ul>
      </div>

      <div>
        @if (team.value(); as t) {
          <div class="card p-4">
            <div class="flex items-start justify-between gap-3">
              <div class="min-w-0">
                <h3 class="text-base font-semibold text-ink">{{ t.name }}</h3>
                <p class="text-sm text-ink-tertiary">{{ t.description || 'No description' }}</p>
              </div>
              <button type="button" class="btn btn-danger btn-sm" (click)="remove(t)"><app-icon name="trash-2" [size]="14" /> Delete</button>
            </div>

            <div class="relative mt-4">
              <label for="member-search" class="field-label">Add a member</label>
              <input id="member-search" type="search" class="input-field h-9" placeholder="Search people by name or email…" autocomplete="off" [ngModel]="query()" (ngModelChange)="query.set($event)" />
              @if (candidates().length) {
                <ul class="card absolute z-10 mt-1 max-h-64 w-full overflow-auto p-1 shadow-lg">
                  @for (u of candidates(); track u.id) {
                    <li>
                      <button type="button" class="flex w-full items-center gap-2 rounded-md px-2 py-1.5 text-left text-sm hover:bg-surface-hover" (click)="addMember(u)">
                        <app-avatar [name]="u.display_name || u.username" [size]="20" />
                        <span class="truncate text-ink">{{ u.display_name || u.username }}</span>
                        <span class="ml-auto truncate text-xs text-ink-tertiary">{{ u.email || u.username }}</span>
                      </button>
                    </li>
                  }
                </ul>
              }
            </div>

            <ul class="mt-4 divide-y divide-line-light rounded-xl border border-line-light">
              @for (m of t.members; track m.id) {
                <li class="flex items-center gap-3 px-3 py-2">
                  <app-avatar [name]="m.display_name || m.username" [size]="24" />
                  <span class="min-w-0 flex-1">
                    <span class="block truncate text-sm text-ink">{{ m.display_name || m.username }}</span>
                    <span class="block truncate text-xs text-ink-tertiary">{{ m.email || m.username }}</span>
                  </span>
                  <button type="button" class="btn btn-ghost btn-icon btn-sm" aria-label="Remove member" (click)="removeMember(m)"><app-icon name="x" [size]="14" /></button>
                </li>
              } @empty {
                <li class="px-3 py-4 text-sm text-ink-tertiary">No members yet.</li>
              }
            </ul>
          </div>
        } @else {
          <div class="card p-6 text-sm text-ink-tertiary">Select a team to manage its members.</div>
        }
      </div>
    </div>
  `,
})
export class TeamsPanelComponent {
  private readonly api = inject(ApiService);
  private readonly notify = inject(NotifyService);

  protected readonly newName = signal('');
  protected readonly newDescription = signal('');
  protected readonly selectedId = signal<string | null>(null);
  protected readonly query = signal('');
  private readonly debounced = signal('');

  protected readonly teams = rxResource({ stream: () => this.api.teams() });
  protected readonly team = rxResource({
    params: () => this.selectedId(),
    stream: ({ params }) => (params ? this.api.team(params) : of(null)),
  });
  private readonly users = rxResource({
    params: () => this.debounced(),
    stream: ({ params }) => (params ? this.api.searchUsers(params) : of([] as User[])),
  });

  protected readonly candidates = computed(() => {
    const members = new Set((this.team.value()?.members ?? []).map((m) => m.id));
    return this.query().trim() ? (this.users.value() ?? []).filter((u) => !members.has(u.id)) : [];
  });

  constructor() {
    effect((onCleanup) => {
      const q = this.query().trim();
      const handle = setTimeout(() => this.debounced.set(q), 200);
      onCleanup(() => clearTimeout(handle));
    });
  }

  protected create(): void {
    const name = this.newName().trim();
    if (!name) return;
    this.api.createTeam({ name, description: this.newDescription().trim() || null }).subscribe({
      next: (t) => {
        this.newName.set('');
        this.newDescription.set('');
        this.teams.reload();
        this.selectedId.set(t.id);
        this.notify.success(`Team ${t.name} created`);
      },
      error: (e: unknown) => this.notify.error(e instanceof Error ? e.message : 'Could not create the team'),
    });
  }

  protected remove(t: Team): void {
    if (!confirm(`Delete the team "${t.name}"? Its shares are removed too.`)) return;
    this.api.deleteTeam(t.id).subscribe({
      next: () => {
        this.selectedId.set(null);
        this.teams.reload();
        this.notify.success('Team deleted');
      },
      error: (e: unknown) => this.notify.error(e instanceof Error ? e.message : 'Could not delete the team'),
    });
  }

  protected addMember(u: User): void {
    const id = this.selectedId();
    if (!id) return;
    this.api.addTeamMember(id, u.id).subscribe({
      next: () => {
        this.query.set('');
        this.team.reload();
        this.teams.reload();
      },
      error: (e: unknown) => this.notify.error(e instanceof Error ? e.message : 'Could not add the member'),
    });
  }

  protected removeMember(u: User): void {
    const id = this.selectedId();
    if (!id) return;
    this.api.removeTeamMember(id, u.id).subscribe({
      next: () => {
        this.team.reload();
        this.teams.reload();
      },
      error: (e: unknown) => this.notify.error(e instanceof Error ? e.message : 'Could not remove the member'),
    });
  }
}
