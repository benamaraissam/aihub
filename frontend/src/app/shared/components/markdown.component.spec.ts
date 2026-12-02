import { TestBed } from '@angular/core/testing';
import { isRelativeLink, MarkdownComponent } from './markdown.component';

describe('MarkdownComponent', () => {
  it('keeps relative links inside the page and emits them', () => {
    const fixture = TestBed.createComponent(MarkdownComponent);
    fixture.componentRef.setInput('content', 'See [the manager](reference/manager.md) and [docs](https://example.com).');
    const clicked: string[] = [];
    fixture.componentInstance.linkClick.subscribe((href) => clicked.push(href));
    fixture.detectChanges();
    const [relative, external] = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('a'));

    const event = new MouseEvent('click', { bubbles: true, cancelable: true });
    relative.dispatchEvent(event);
    expect(event.defaultPrevented).toBe(true);
    expect(clicked).toEqual(['reference/manager.md']);
    expect(external.getAttribute('target')).toBe('_blank');
  });

  it('tells file links from URLs and anchors', () => {
    expect(isRelativeLink('reference/manager.md')).toBe(true);
    expect(isRelativeLink('../x.md')).toBe(true);
    expect(isRelativeLink('https://example.com')).toBe(false);
    expect(isRelativeLink('mailto:a@b.c')).toBe(false);
    expect(isRelativeLink('#section')).toBe(false);
    expect(isRelativeLink('//cdn.example.com/x')).toBe(false);
  });

  it('gives relative links a real address for new tabs, still opening them in place on a plain click', () => {
    const fixture = TestBed.createComponent(MarkdownComponent);
    fixture.componentRef.setInput('content', '[guide](reference/guide.md) [repo file](docs/a.md)');
    fixture.componentRef.setInput('linkHref', (href: string) =>
      href.startsWith('docs/') ? `https://github.com/acme/tool/blob/HEAD/${href}` : `/skills/demo?file=${encodeURIComponent(href)}`,
    );
    const clicked: string[] = [];
    fixture.componentInstance.linkClick.subscribe((href) => clicked.push(href));
    fixture.detectChanges();
    const [guide, repo] = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('a'));
    expect(guide.getAttribute('href')).toBe('/skills/demo?file=reference%2Fguide.md');
    expect(repo.getAttribute('target')).toBe('_blank');

    const plain = new MouseEvent('click', { bubbles: true, cancelable: true });
    guide.dispatchEvent(plain);
    expect(plain.defaultPrevented).toBe(true);
    expect(clicked).toEqual(['reference/guide.md']);

    const newTab = new MouseEvent('click', { bubbles: true, cancelable: true, ctrlKey: true });
    guide.dispatchEvent(newTab);
    expect(newTab.defaultPrevented).toBe(false);

    const external = new MouseEvent('click', { bubbles: true, cancelable: true });
    repo.dispatchEvent(external);
    expect(external.defaultPrevented).toBe(false);
    expect(clicked).toEqual(['reference/guide.md']);
  });
});
