import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { ApiService } from '../../core/api/api.service';
import { BytesPipe } from '../../core/utils/format.pipes';
import { CodeBlockComponent } from '../../shared/components/code-block.component';
import { ErrorAlertComponent } from '../../shared/components/error-alert.component';

@Component({
  selector: 'app-file-viewer',
  imports: [CodeBlockComponent, ErrorAlertComponent, BytesPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block min-w-0' },
  template: `
    @if (file.error()) {
      <app-error-alert [error]="file.error()" [retryable]="true" (retry)="file.reload()" />
    } @else if (file.hasValue()) {
      @let f = file.value();
      @if (f.is_binary) {
        <div class="card p-6 text-sm text-ink-tertiary">Binary file ({{ f.size | bytes }}). Download the skill to access it.</div>
      } @else {
        <app-code-block [title]="f.path" [code]="f.content" maxHeight="600px" />
      }
    } @else {
      <div class="skeleton h-64"></div>
    }
  `,
})
export class FileViewerComponent {
  private readonly api = inject(ApiService);
  readonly name = input.required<string>();
  readonly path = input.required<string>();
  readonly version = input<string | undefined>(undefined);

  protected readonly file = rxResource({
    params: () => ({ name: this.name(), path: this.path(), version: this.version() }),
    stream: ({ params }) => this.api.skillFile(params.name, params.path, params.version),
  });
}
