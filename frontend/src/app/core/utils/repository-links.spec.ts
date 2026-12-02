import { repositoryFileUrl } from './repository-links';

describe('repositoryFileUrl', () => {
  it('points relative README links at the repository file', () => {
    expect(repositoryFileUrl('https://github.com/acme/tool', 'docs/setup.md')).toBe('https://github.com/acme/tool/blob/HEAD/docs/setup.md');
    expect(repositoryFileUrl('https://github.com/acme/tool.git', './a/../b.md#x')).toBe('https://github.com/acme/tool/blob/HEAD/b.md#x');
    expect(repositoryFileUrl('https://gitlab.com/acme/tool/', 'README.md')).toBe('https://gitlab.com/acme/tool/-/blob/HEAD/README.md');
  });

  it('gives up on unknown hosts and escaping links', () => {
    expect(repositoryFileUrl(null, 'a.md')).toBeNull();
    expect(repositoryFileUrl('https://dev.azure.com/o/p/_git/r', 'a.md')).toBeNull();
    expect(repositoryFileUrl('https://github.com/acme/tool', '../x.md')).toBeNull();
  });
});
