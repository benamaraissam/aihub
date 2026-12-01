import { ClientConfigs, Page, ServerSummary, User } from '../app/core/api/models';

export const API = 'http://127.0.0.1:5080';

export const USER: User = {
  id: 'u1',
  username: 'alice',
  display_name: 'Alice',
  email: 'alice@example.test',
  avatar_url: null,
  is_admin: false,
  created_at: '2026-01-01T00:00:00Z',
};

export function server(overrides: Partial<ServerSummary> = {}): ServerSummary {
  return {
    id: 's1',
    name: 'io.github.modelcontextprotocol/time',
    slug: 'io-github-modelcontextprotocol-time',
    title: 'Time & Timezones',
    summary: 'Current time and timezone conversions.',
    icon_url: null,
    tags: ['time'],
    auth_type: 'none',
    status: 'approved',
    is_featured: false,
    is_verified: true,
    gateway_enabled: true,
    gateway_url: `${API}/gateway/io-github-modelcontextprotocol-time/mcp`,
    visibility: 'public',
    install_count: 12,
    rating_avg: 4.5,
    rating_count: 2,
    updated_at: '2026-11-01T00:00:00Z',
    category: null,
    owner: USER,
    latest_version: null,
    ...overrides,
  };
}

export function page<T>(items: T[], total = items.length, pageNo = 1, pageSize = 24): Page<T> {
  return { items, total, page: pageNo, page_size: pageSize };
}

export const GATEWAY_URL = `${API}/gateway/io-github-modelcontextprotocol-time/mcp`;

export const TIME_CONFIGS: ClientConfigs = {
  mode: 'gateway',
  url: GATEWAY_URL,
  claude_desktop: { mcpServers: { time: { command: 'npx', args: ['-y', 'mcp-remote', GATEWAY_URL] } } },
  claude_code_plugin: { mcpServers: { time: { type: 'http', url: GATEWAY_URL } } },
  cursor: { mcpServers: { time: { url: GATEWAY_URL } } },
  vscode: { servers: { time: { type: 'http', url: GATEWAY_URL } } },
  cli: `claude mcp add --transport http time ${GATEWAY_URL}`,
  local_stdio: {
    claude_desktop: { mcpServers: { time: { command: 'uvx', args: ['mcp-server-time'] } } },
    cursor: { mcpServers: { time: { command: 'uvx', args: ['mcp-server-time'] } } },
    vscode: { servers: { time: { type: 'stdio', command: 'uvx', args: ['mcp-server-time'] } } },
    cli: 'claude mcp add time -- uvx mcp-server-time',
  },
};
