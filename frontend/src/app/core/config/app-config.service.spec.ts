import { AppConfigService } from './app-config.service';

describe('AppConfigService', () => {
  const service = () => new AppConfigService();

  it('reads the Agentic config.json (apiUrl ends in /api)', () => {
    const config = service();
    config.set({ production: true, apiUrl: 'http://127.0.0.1:5080/api/' });
    expect(config.apiBase).toBe('http://127.0.0.1:5080');
    expect(config.production).toBe(true);
    expect(config.url('/api/servers')).toBe('http://127.0.0.1:5080/api/servers');
  });

  it('treats "/api" or an empty apiUrl as same origin', () => {
    const config = service();
    config.set({ apiUrl: '/api' });
    expect(config.apiBase).toBe('');
    config.set({ apiUrl: '' });
    expect(config.apiBase).toBe('');
    expect(config.production).toBe(false);
  });

  it('still reads the legacy apiBaseUrl', () => {
    const config = service();
    config.set({ apiBaseUrl: 'http://127.0.0.1:5080/' });
    expect(config.apiBase).toBe('http://127.0.0.1:5080');
  });
});
