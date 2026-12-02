import { TestBed } from '@angular/core/testing';
import { ShellSnippetComponent } from './shell-snippet.component';

describe('ShellSnippetComponent', () => {
  afterEach(() => localStorage.clear());

  it('switches between the macOS / Linux and Windows commands and remembers the choice', () => {
    const fixture = TestBed.createComponent(ShellSnippetComponent);
    fixture.componentRef.setInput('unix', 'unzip a.zip');
    fixture.componentRef.setInput('windows', 'Expand-Archive a.zip');
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('unzip a.zip'); // jsdom is not Windows

    el.querySelector<HTMLButtonElement>('[data-testid="shell-windows"]')!.click();
    fixture.detectChanges();
    expect(el.textContent).toContain('Expand-Archive a.zip');
    expect(el.textContent).toContain('PowerShell');
    expect(localStorage.getItem('mcp-store.shell')).toBe('windows');
  });
});
