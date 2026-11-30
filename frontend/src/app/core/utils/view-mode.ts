import { signal, WritableSignal } from '@angular/core';

export type ViewMode = 'grid' | 'list';

/** Grid/list preference per catalogue, remembered in localStorage when available. */
export function viewModeSignal(key: string): { mode: WritableSignal<ViewMode>; set: (mode: ViewMode) => void } {
  const storageKey = `mcp-store.view.${key}`;
  let initial: ViewMode = 'grid';
  try {
    if (localStorage.getItem(storageKey) === 'list') initial = 'list';
  } catch {
    /* storage unavailable */
  }
  const mode = signal<ViewMode>(initial);
  return {
    mode,
    set: (value: ViewMode) => {
      mode.set(value);
      try {
        localStorage.setItem(storageKey, value);
      } catch {
        /* storage unavailable */
      }
    },
  };
}
