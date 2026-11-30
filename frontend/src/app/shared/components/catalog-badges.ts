import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { AuthType, PublicationStatus, TransportType } from '../../core/api/models';
import { IconComponent } from '../icon/icon.component';
import { IconName } from '../icon/icons';

const AUTH: Record<AuthType, { label: string; icon: IconName; variant: string }> = {
  none: { label: 'No auth', icon: 'lock-open', variant: 'badge-secondary' },
  oauth2: { label: 'OAuth 2.0', icon: 'shield-check', variant: 'badge-info' },
  api_key: { label: 'API key', icon: 'key-round', variant: 'badge-warning' },
};

@Component({
  selector: 'app-auth-type-badge',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span class="badge" [class]="meta().variant"><app-icon [name]="meta().icon" [size]="12" /> {{ meta().label }}</span>`,
})
export class AuthTypeBadgeComponent {
  readonly type = input.required<AuthType>();
  protected readonly meta = computed(() => AUTH[this.type()] ?? AUTH.none);
}

@Component({
  selector: 'app-transport-badge',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (hosted()) {
      <span class="badge badge-accent font-mono" title="stdio server hosted by the store gateway (Streamable HTTP)">
        <app-icon name="cloud" [size]="12" /> {{ compact() ? 'hosted' : 'streamable-http · hosted' }}
      </span>
    } @else {
      <span class="badge badge-outline font-mono" [title]="transport()">
        <app-icon [name]="transport() === 'stdio' ? 'terminal' : 'globe'" [size]="12" /> {{ compact() ? short() : transport() }}
      </span>
    }
  `,
})
export class TransportBadgeComponent {
  readonly transport = input.required<TransportType>();
  readonly hosted = input(false);
  /** Short labels for dense cards and rows. */
  readonly compact = input(false);
  protected readonly short = computed(() => (this.transport() === 'streamable-http' ? 'http' : this.transport()));
}

const STATUS: Record<PublicationStatus, string> = {
  approved: 'badge-success',
  pending: 'badge-warning',
  rejected: 'badge-destructive',
  draft: 'badge-secondary',
  archived: 'badge-secondary',
};

@Component({
  selector: 'app-status-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span class="badge capitalize" [class]="variant()">{{ status() }}</span>`,
})
export class StatusBadgeComponent {
  readonly status = input.required<PublicationStatus>();
  protected readonly variant = computed(() => STATUS[this.status()] ?? 'badge-secondary');
}

@Component({
  selector: 'app-rating',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <span class="inline-flex items-center gap-1 text-ink-tertiary" [class.text-xs]="size() === 'sm'" [class.text-sm]="size() === 'md'">
      <app-icon name="star" [size]="size() === 'sm' ? 14 : 16" svgClass="fill-warning-400 text-warning-400" />
      <span class="font-medium text-ink">{{ value() ? value().toFixed(1) : '–' }}</span>
      @if (count() !== null) {
        <span>({{ count() }})</span>
      }
      <span class="sr-only">out of 5</span>
    </span>
  `,
})
export class RatingComponent {
  readonly value = input.required<number>();
  readonly count = input<number | null>(null);
  readonly size = input<'sm' | 'md'>('sm');
}
