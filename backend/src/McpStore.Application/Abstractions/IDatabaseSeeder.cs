namespace McpStore.Application.Abstractions;

/// <summary>
/// Adds data to the database at start-up, after migrations. The store registers none: a new store starts empty
/// (no categories, users, servers or skills). Tests register one to load their fixtures.
/// </summary>
public interface IDatabaseSeeder
{
    Task SeedAsync(CancellationToken cancellationToken = default);
}
