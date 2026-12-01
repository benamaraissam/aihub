import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { BootService } from './core/services/boot.service';
import { ThemeService } from './core/services/theme.service';
import { IconComponent } from './shared/icon/icon.component';

/** Root: the API-unreachable screen, or the router (the signed-in layout is the `AppShellComponent` route). */
@Component({
  selector: 'app-root',
  imports: [RouterOutlet, IconComponent],
  templateUrl: './app.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  protected readonly boot = inject(BootService);

  constructor() {
    inject(ThemeService); // applies the persisted theme immediately
  }

  protected reload(): void {
    window.location.reload();
  }
}
