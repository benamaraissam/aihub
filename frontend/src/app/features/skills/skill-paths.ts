/**
 * Resolves a link found in a skill file (e.g. `reference/manager.md` in SKILL.md) to a path inside the skill folder.
 * Returns null for links that leave the folder or are empty. Query strings and #fragments are dropped.
 */
export function resolveSkillPath(fromFile: string, href: string): string | null {
  let target = href.split(/[?#]/)[0];
  try {
    target = decodeURIComponent(target);
  } catch {
    // keep the raw value
  }
  if (!target) return null;
  const parts = target.startsWith('/') ? [] : fromFile.split('/').slice(0, -1);
  for (const segment of target.split('/')) {
    if (segment === '' || segment === '.') continue;
    if (segment === '..') {
      if (!parts.length) return null;
      parts.pop();
    } else {
      parts.push(segment);
    }
  }
  return parts.length ? parts.join('/') : null;
}

/** App address of a skill file: the skill page with the file open in its Files tab. */
export function skillFileUrl(name: string, path: string): string {
  return `/skills/${encodeURIComponent(name)}?file=${encodeURIComponent(path)}`;
}

/** Markdown of a skill file without its YAML frontmatter (SKILL.md starts with one). */
export function stripFrontmatter(content: string): string {
  const m = /^---\r?\n[\s\S]*?\r?\n---\r?\n?/.exec(content);
  return m ? content.slice(m[0].length) : content;
}
