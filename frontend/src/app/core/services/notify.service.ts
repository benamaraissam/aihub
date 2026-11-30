import { Injectable, inject } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';

/** Toast notifications (Material snack bar styled by the design system). */
@Injectable({ providedIn: 'root' })
export class NotifyService {
  private readonly snack = inject(MatSnackBar);

  success(message: string): void {
    this.snack.open(message, 'OK', { duration: 3500, panelClass: 'snack-success', horizontalPosition: 'end', verticalPosition: 'bottom' });
  }

  error(message: string): void {
    this.snack.open(message, 'Dismiss', { duration: 7000, panelClass: 'snack-error', horizontalPosition: 'end', verticalPosition: 'bottom' });
  }
}
