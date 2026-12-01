namespace McpStore.Application.Catalog;

/// <summary>A built-in catalogue category (the icon is a name the web app maps to one of its icons).</summary>
public sealed record DefaultCategory(string Slug, string Name, string Description, string Icon);

/// <summary>
/// Categories every store has, created at start-up when missing (matched by slug; existing rows are never changed or
/// removed). Servers and skills pick one when they are published or edited.
/// </summary>
public static class DefaultCategories
{
    public static IReadOnlyList<DefaultCategory> All { get; } =
    [
        new("architecture", "Architecture", "System design, diagrams, ADRs, patterns", "layers"),
        new("developer-tools", "Developer Tools", "Code, repositories, CI/CD", "code"),
        new("testing", "Testing & Quality", "Tests, QA, code review", "flask-conical"),
        new("data", "Data & Databases", "SQL, warehouses, analytics", "database"),
        new("cloud", "Cloud & DevOps", "Infrastructure, deployments", "cloud"),
        new("observability", "Monitoring & Observability", "Logs, metrics, alerts, incidents", "activity"),
        new("security", "Security & Identity", "IAM, secrets, scanning", "shield"),
        new("ai", "AI & Search", "Models, retrieval, web search", "sparkles"),
        new("documentation", "Documentation", "Docs, wikis, knowledge bases", "book-open"),
        new("project-management", "Project Management", "Work items, boards, planning", "kanban"),
        new("productivity", "Productivity", "Calendars, files, tasks", "calendar"),
        new("communication", "Communication", "Chat, email, notifications", "message-square"),
        new("integrations", "APIs & Integrations", "REST APIs, webhooks, SaaS connectors", "plug"),
        new("finance", "Finance", "Payments, accounting", "wallet"),
    ];
}
