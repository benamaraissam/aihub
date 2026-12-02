import { resolveSkillPath, stripFrontmatter } from './skill-paths';

describe('resolveSkillPath', () => {
  it('resolves links relative to the file that holds them', () => {
    expect(resolveSkillPath('SKILL.md', 'reference/manager.md')).toBe('reference/manager.md');
    expect(resolveSkillPath('SKILL.md', './reference/manager.md#roles')).toBe('reference/manager.md');
    expect(resolveSkillPath('reference/manager.md', 'api.md')).toBe('reference/api.md');
    expect(resolveSkillPath('reference/manager.md', '../scripts/run%20me.py')).toBe('scripts/run me.py');
    expect(resolveSkillPath('reference/manager.md', '/SKILL.md')).toBe('SKILL.md');
  });

  it('rejects links leaving the skill folder', () => {
    expect(resolveSkillPath('SKILL.md', '../other/SKILL.md')).toBeNull();
    expect(resolveSkillPath('SKILL.md', '#top')).toBeNull();
  });
});

describe('stripFrontmatter', () => {
  it('removes the YAML header only', () => {
    expect(stripFrontmatter('---\nname: x\n---\n# Title')).toBe('# Title');
    expect(stripFrontmatter('# Title')).toBe('# Title');
  });
});
