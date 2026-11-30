import { Injectable, inject, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterStateSnapshot, TitleStrategy } from '@angular/router';

/** Sets `document.title` from the route `title` and exposes it for the glass header. */
@Injectable({ providedIn: 'root' })
export class AppTitleStrategy extends TitleStrategy {
  private readonly title = inject(Title);
  readonly pageTitle = signal('MCP Store');

  override updateTitle(snapshot: RouterStateSnapshot): void {
    const title = this.buildTitle(snapshot);
    this.pageTitle.set(title ?? 'MCP Store');
    this.title.setTitle(title ? `${title} · MCP Store` : 'MCP Store');
  }

  /** Lets detail pages refine the title once their data is loaded. */
  setPageTitle(title: string): void {
    this.pageTitle.set(title);
    this.title.setTitle(`${title} · MCP Store`);
  }
}
