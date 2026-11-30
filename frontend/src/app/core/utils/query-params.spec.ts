import { mergeQuery, toPage } from './query-params';

describe('mergeQuery', () => {
  it('drops empty values and resets the page on filter changes', () => {
    expect(mergeQuery({ q: 'time', auth: 'oauth2', page: 3 }, { transport: 'stdio' })).toEqual({ q: 'time', auth: 'oauth2', transport: 'stdio' });
    expect(mergeQuery({ q: 'time', auth: 'oauth2' }, { auth: '' })).toEqual({ q: 'time' });
  });

  it('keeps the requested page and omits page=1', () => {
    expect(mergeQuery({ q: 'x', page: 1 }, { page: 2 })).toEqual({ q: 'x', page: '2' });
    expect(mergeQuery({ q: 'x', page: 2 }, { page: 1 })).toEqual({ q: 'x' });
  });
});

describe('toPage', () => {
  it('parses positive integers and falls back to 1', () => {
    expect(toPage('3')).toBe(3);
    expect(toPage(undefined)).toBe(1);
    expect(toPage('-2')).toBe(1);
    expect(toPage('abc')).toBe(1);
  });
});
