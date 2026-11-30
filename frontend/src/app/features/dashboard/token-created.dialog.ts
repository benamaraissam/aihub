import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { CodeBlockComponent } from '../../shared/components/code-block.component';

@Component({
  selector: 'app-token-created-dialog',
  imports: [MatDialogModule, CodeBlockComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 mat-dialog-title>Your new token</h2>
    <mat-dialog-content>
      <p class="mb-3 text-sm text-ink-secondary">Copy it now — it will not be shown again.</p>
      <app-code-block [code]="data.token" />
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button type="button" class="btn btn-primary" mat-dialog-close cdkFocusInitial>Done</button>
    </mat-dialog-actions>
  `,
})
export class TokenCreatedDialogComponent {
  protected readonly data = inject<{ token: string }>(MAT_DIALOG_DATA);
}
