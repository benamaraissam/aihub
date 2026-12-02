import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import DOMPurify from 'dompurify';
import { marked } from 'marked';

/** Renders GitHub-flavoured Markdown, sanitised with DOMPurify (READMEs and SKILL.md bodies are untrusted). */
export function renderMarkdown(source: string): string {
  const html = marked.parse(source, { async: false, gfm: true, breaks: false });
  const clean = DOMPurify.sanitize(html, { USE_PROFILES: { html: true } });
  // Open external links in a new tab without leaking the opener.
  return clean.replace(/<a href="(https?:[^"]*)"/g, '<a href="$1" target="_blank" rel="noopener noreferrer"');
}

/** True for links to a file next to the document (`reference/guide.md`, `../x.md`, `/docs/a.md`), not URLs or #anchors. */
export function isRelativeLink(href: string | null | undefined): href is string {
  return !!href && !/^([a-z][a-z0-9+.-]*:|#|\/\/)/i.test(href);
}

@Component({
  selector: 'app-markdown',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block', '(click)': 'onClick($event)' },
  template: `<div class="markdown" [innerHTML]="html()"></div>`,
})
export class MarkdownComponent {
  private readonly sanitizer = inject(DomSanitizer);
  readonly content = input<string>('');
  /**
   * Emits the href of a clicked relative link (a file next to the document). Those links never navigate the app:
   * the page decides what they open (a skill's Files tab, for example).
   */
  readonly linkClick = output<string>();
  // Already sanitised by DOMPurify; bypass Angular's second pass so link targets survive.
  protected readonly html = computed<SafeHtml>(() => this.sanitizer.bypassSecurityTrustHtml(renderMarkdown(this.content() ?? '')));

  protected onClick(event: MouseEvent): void {
    const link = (event.target as HTMLElement | null)?.closest('a');
    const href = link?.getAttribute('href');
    if (!isRelativeLink(href)) return;
    event.preventDefault();
    this.linkClick.emit(href);
  }
}
