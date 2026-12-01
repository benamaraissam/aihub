import { skillNames } from './add-version-dialog.component';

describe('skillNames', () => {
  it('splits, trims, lowercases and de-duplicates bundled skill names', () => {
    expect(skillNames('pdf-processing, SQL-query-review ,pdf-processing')).toEqual(['pdf-processing', 'sql-query-review']);
    expect(skillNames('a b;c')).toEqual(['a', 'b', 'c']);
    expect(skillNames('  ')).toEqual([]);
  });
});
