/** Runtime settings loaded from `assets/config.json` (replaced per deployment, no rebuild needed). */
export interface AppConfig {
  /**
   * Origin of the MCP Store API, e.g. `http://127.0.0.1:5080`.
   * An empty string means "same origin" (the SPA is served behind a reverse proxy such as nginx).
   */
  apiBaseUrl: string;
}
