/**
 * Web URL of a file in a GitHub or GitLab repository, for relative links in a README (`docs/setup.md`). Null for other
 * hosts, links leaving the repository, or when no repository URL is known.
 */
export function repositoryFileUrl(repositoryUrl: string | null | undefined, href: string): string | null {
  if (!repositoryUrl) return null;
  let repo: URL;
  try {
    repo = new URL(repositoryUrl.replace(/\.git$/, ''));
  } catch {
    return null;
  }
  if (repo.protocol !== 'https:') return null;
  const [path, fragment] = href.split('#', 2);
  const parts: string[] = [];
  for (const segment of path.split('/')) {
    if (segment === '' || segment === '.') continue;
    if (segment === '..') {
      if (!parts.length) return null;
      parts.pop();
    } else {
      parts.push(segment);
    }
  }
  if (!parts.length) return null;
  const base = repo.origin + repo.pathname.replace(/\/+$/, '');
  const hash = fragment ? `#${fragment}` : '';
  if (repo.hostname === 'github.com') return `${base}/blob/HEAD/${parts.join('/')}${hash}`;
  if (repo.hostname === 'gitlab.com') return `${base}/-/blob/HEAD/${parts.join('/')}${hash}`;
  return null;
}
