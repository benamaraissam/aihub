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

/**
 * Gives relative links (files next to the document) a real address from `map`, so they also open in a new tab. The
 * original link stays in `data-file`. Links `map` cannot place keep their href (clicks on them are still handled).
 */
export function rewriteRelativeLinks(html: string, map: (href: string) => string | null): string {
  const template = document.createElement('template');
  template.innerHTML = html;
  for (const a of Array.from(template.content.querySelectorAll('a[href]'))) {
    const href = a.getAttribute('href');
    if (!isRelativeLink(href)) continue;
    const target = map(href);
    if (!target) continue;
    a.setAttribute('data-file', href);
    a.setAttribute('href', target);
    if (/^https?:/i.test(target)) {
      a.setAttribute('target', '_blank');
      a.setAttribute('rel', 'noopener noreferrer');
    }
  }
  return template.innerHTML;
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
  /** Address of a relative link (an app URL or an external one), used when it is opened in a new tab. */
  readonly linkHref = input<((href: string) => string | null) | null>(null);
  // Already sanitised by DOMPurify; bypass Angular's second pass so link targets survive.
  protected readonly html = computed<SafeHtml>(() => {
    const html = renderMarkdown(this.content() ?? '');
    const map = this.linkHref();
    return this.sanitizer.bypassSecurityTrustHtml(map ? rewriteRelativeLinks(html, map) : html);
  });

  protected onClick(event: MouseEvent): void {
    const link = (event.target as HTMLElement | null)?.closest('a');
    const original = link?.getAttribute('data-file') ?? link?.getAttribute('href');
    if (!link || !isRelativeLink(original)) return;
    const placed = link.hasAttribute('data-file');
    // External addresses open as links; so does a placed link opened in a new tab or window.
    if (placed && (link.getAttribute('target') === '_blank' || event.ctrlKey || event.metaKey || event.shiftKey || event.button !== 0)) return;
    event.preventDefault();
    this.linkClick.emit(original);
  }
}
