import { headersFrom } from './add-version-dialog.component';

describe('headersFrom', () => {
  it('turns names into header definitions and keeps the previous ones', () => {
    const previous = [{ name: 'X-PAT', value: 'Basic <pat>', description: 'Personal token', secret: true }];
    expect(headersFrom('x-pat, X-Organization, X-Organization', previous)).toEqual([
      previous[0],
      { name: 'X-Organization', value: '<X-Organization>', description: null, secret: true },
    ]);
    expect(headersFrom('  ', previous)).toEqual([]);
  });
});
