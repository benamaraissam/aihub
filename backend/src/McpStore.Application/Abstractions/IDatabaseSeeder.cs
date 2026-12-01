namespace McpStore.Application.Abstractions;

/// <summary>
/// Adds data to the database at start-up, after migrations, in registration order. The store only adds its built-in
/// categories (<c>DefaultCategories</c>): no users, servers or skills. Tests register one to load their fixtures.
/// </summary>
public interface IDatabaseSeeder
{
    Task SeedAsync(CancellationToken cancellationToken = default);
}
