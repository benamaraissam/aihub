import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { ApiService } from '../../core/api/api.service';
import { CopyButtonComponent } from '../../shared/components/copy-button.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';
import { IconComponent } from '../../shared/icon/icon.component';
import { ClientKey, ConfigTabsComponent } from './config-tabs.component';

/**
 * Install instructions from `GET /api/servers/{slug}/configs`: leads with the Streamable HTTP URL
 * (remote or store gateway), then per-client snippets, then the local stdio fallback.
 */
@Component({
  selector: 'app-install-tab',
  imports: [ConfigTabsComponent, CopyButtonComponent, ErrorAlertComponent, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './install-tab.component.html',
})
export class InstallTabComponent {
  private readonly api = inject(ApiService);
  readonly slug = input.required<string>();
  readonly version = input<string | undefined>(undefined);
  protected readonly localOrder: ClientKey[] = ['claude_desktop', 'cursor', 'vscode', 'cli'];

  protected readonly configs = rxResource({
    params: () => ({ slug: this.slug(), version: this.version() }),
    stream: ({ params }) => this.api.serverConfigs(params.slug, params.version),
  });
}
