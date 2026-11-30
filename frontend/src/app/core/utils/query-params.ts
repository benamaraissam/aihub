export type QueryPatch = Record<string, string | number | null | undefined>;

/**
 * Merges a filter change into the current list query (React `useSearchParams` semantics):
 * empty values are dropped and any change other than `page` resets pagination.
 */
export function mergeQuery(current: QueryPatch, patch: QueryPatch): Record<string, string> {
  const merged: QueryPatch = { ...current, ...patch };
  if (!('page' in patch)) {
    delete merged['page'];
  }
  const result: Record<string, string> = {};
  for (const [key, value] of Object.entries(merged)) {
    if (value !== undefined && value !== null && value !== '' && value !== 0) {
      result[key] = String(value);
    }
  }
  if (result['page'] === '1') {
    delete result['page'];
  }
  return result;
}

export function toPage(value: string | number | undefined | null): number {
  const n = Number(value ?? 1);
  return Number.isFinite(n) && n >= 1 ? Math.floor(n) : 1;
}
