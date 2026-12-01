/**
 * Runtime settings loaded from `assets/config.json` (replaced per deployment, no rebuild needed), in Agentic's
 * schema: `{ "production": false, "apiUrl": "http://127.0.0.1:5080/api" }`. Sign-in providers are not here: the SPA
 * reads them from `GET {apiUrl}/auth/config`.
 */
export interface AppConfigFile {
  production?: boolean;
  /** Base URL of the REST API, ending in `/api`; an empty string or `/api` means same origin. */
  apiUrl?: string;
  /** Legacy: origin of the API without `/api` (still read when `apiUrl` is absent). */
  apiBaseUrl?: string;
}

/** Normalized runtime settings. */
export interface AppConfig {
  production: boolean;
  /**
   * Origin of the MCP Store API, e.g. `http://127.0.0.1:5080`.
   * An empty string means "same origin" (the SPA is served behind a reverse proxy such as nginx).
   */
  apiBaseUrl: string;
}
