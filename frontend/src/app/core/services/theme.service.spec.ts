import { TestBed } from '@angular/core/testing';
import { ThemeService } from './theme.service';

describe('ThemeService', () => {
  const root = document.documentElement;
  const originalMatchMedia = window.matchMedia;

  const prefersDark = (dark: boolean) => {
    window.matchMedia = ((query: string) => ({ ...originalMatchMedia(query), matches: dark && query.includes('dark') })) as typeof window.matchMedia;
  };

  beforeEach(() => {
    localStorage.clear();
    root.removeAttribute('data-theme');
    root.classList.remove('dark');
    TestBed.resetTestingModule();
  });

  afterEach(() => (window.matchMedia = originalMatchMedia));

  it('defaults to the system preference without persisting it', () => {
    prefersDark(true);
    const theme = TestBed.inject(ThemeService);
    expect(theme.theme()).toBe('dark');
    expect(root.getAttribute('data-theme')).toBe('dark');
    expect(root.classList.contains('dark')).toBe(true);
    expect(localStorage.getItem('theme')).toBeNull();
  });

  it('restores the stored theme over the system preference', () => {
    prefersDark(true);
    localStorage.setItem('theme', 'light');
    expect(TestBed.inject(ThemeService).theme()).toBe('light');
    expect(root.getAttribute('data-theme')).toBe('light');
  });

  it('toggles, updates <html> and persists the choice', () => {
    prefersDark(false);
    const theme = TestBed.inject(ThemeService);
    expect(theme.theme()).toBe('light');
    theme.toggle();
    expect(theme.theme()).toBe('dark');
    expect(root.getAttribute('data-theme')).toBe('dark');
    expect(root.classList.contains('dark')).toBe(true);
    expect(localStorage.getItem('theme')).toBe('dark');
    theme.toggle();
    expect(root.classList.contains('dark')).toBe(false);
    expect(localStorage.getItem('theme')).toBe('light');
  });

  it('ignores invalid stored values', () => {
    prefersDark(false);
    localStorage.setItem('theme', 'purple');
    expect(TestBed.inject(ThemeService).theme()).toBe('light');
  });
});
