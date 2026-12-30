using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ServiceDesk.Infrastructure.Persistence;

namespace ServiceDesk.IntegrationTests.Support;

/// <summary>
/// Owns one SQL Server database per test class. Migrations and seeding run once; before every test
/// the mutable tables are cleared and the reference/admin seed is re-applied so tests stay isolated
/// without creating and dropping dozens of LocalDB databases.
/// </summary>
public abstract class SqlApiFixture : IAsyncLifetime
{
    private const string ResetSql =
        """
        UPDATE [RefreshTokens] SET [ReplacedByTokenId] = NULL;
        DELETE FROM [AuditLogs];
        DELETE FROM [OutboxMessages];
        DELETE FROM [RefreshTokens];
        DELETE FROM [RolePermissions];
        DELETE FROM [AspNetUserRoles];
        DELETE FROM [AspNetUserClaims];
        DELETE FROM [AspNetUserLogins];
        DELETE FROM [AspNetUserTokens];
        DELETE FROM [EmployeeProfiles];
        DELETE FROM [AspNetUsers];
        DELETE FROM [Permissions];
        DELETE FROM [AspNetRoleClaims];
        DELETE FROM [AspNetRoles];
        DELETE FROM [Departments];
        """;

    public ServiceDeskTestFactory Factory { get; private set; } = null!;

    protected abstract ServiceDeskTestFactory CreateFactory();

    public async Task InitializeAsync()
    {
        Factory = CreateFactory();

        // Starting the host here makes sure services are available before the schema is applied.
        using (Factory.CreateClient())
        {
        }

        await using var scope = Factory.Services.CreateAsyncScope();
        var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
        await initializer.InitializeAsync(applyMigrations: true, seedLocalAccounts: true);
    }

    public async Task ResetAsync()
    {
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();
            await dbContext.Database.ExecuteSqlRawAsync(ResetSql);
        }

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
            await initializer.InitializeAsync(applyMigrations: false, seedLocalAccounts: true);
        }
    }

    public Task DisposeAsync()
    {
        Factory.Dispose();
        return Factory.DropDatabaseAsync();
    }
}

public sealed class AuthenticationApiFixture : SqlApiFixture
{
    protected override ServiceDeskTestFactory CreateFactory() => new();
}

public sealed class AuthorizationApiFixture : SqlApiFixture
{
    protected override ServiceDeskTestFactory CreateFactory() => new();
}

public sealed class PersistenceApiFixture : SqlApiFixture
{
    protected override ServiceDeskTestFactory CreateFactory() => new();
}

public sealed class RateLimitApiFixture : SqlApiFixture
{
    protected override ServiceDeskTestFactory CreateFactory() => new(settings =>
    {
        settings["Auth:RateLimitPermitLimit"] = "2";
        settings["Auth:RateLimitWindowSeconds"] = "60";
    });
}
