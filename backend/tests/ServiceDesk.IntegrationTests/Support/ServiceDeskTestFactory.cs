using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ServiceDesk.Application.Common.Interfaces;

namespace ServiceDesk.IntegrationTests.Support;

/// <summary>
/// Boots the real API against an isolated SQL Server database. The database is created by the
/// fixture through DatabaseInitializer (EF migrations) rather than at host startup so migrations
/// and seeding finish before any test request is sent.
/// </summary>
public sealed class ServiceDeskTestFactory : WebApplicationFactory<Program>
{
    public const string AdminEmail = "admin@servicedesk.test";
    public const string AdminPassword = "Admin!Passw0rd-2026";
    public const string AllowedOrigin = "http://localhost:4200";
    public const string TestSigningKey = "integration-test-only-signing-key-not-a-real-secret-2026";

    private readonly Dictionary<string, string?> _settings;
    private readonly string _environment;
    private readonly List<(string Name, string? PreviousValue)> _environmentChanges = [];
    private bool _environmentRestored;

    public ServiceDeskTestFactory(
        Action<Dictionary<string, string?>>? configure = null,
        string environment = "Testing")
    {
        _environment = environment;
        DatabaseName = $"ServiceDesk_Test_{Guid.NewGuid():N}";
        ConnectionString = BuildConnectionString(DatabaseName);
        EmailSender = new FakeAccountEmailSender();

        _settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["ConnectionStrings:ServiceDesk"] = ConnectionString,
            ["Auth:Issuer"] = "ServiceDesk.Tests",
            ["Auth:Audience"] = "ServiceDesk.Tests.Client",
            ["Auth:SigningKey"] = TestSigningKey,
            ["Auth:AccessMinutes"] = "10",
            ["Auth:RefreshDays"] = "7",
            ["Auth:LockoutMinutes"] = "15",
            ["Auth:MaxFailedAccessAttempts"] = "5",
            ["Auth:AllowedOrigins:0"] = AllowedOrigin,
            ["Auth:RateLimitPermitLimit"] = "10000",
            ["Auth:RateLimitWindowSeconds"] = "60",
            ["Database:ApplyMigrationsOnStartup"] = "false",
            ["Seed:Enabled"] = "false",
            ["Seed:AdminEmail"] = AdminEmail,
            ["Seed:AdminPassword"] = AdminPassword,
            ["Seed:AdminDepartmentCode"] = "ENG",
            ["Seed:AdminFullName"] = "Ada Administrator",
            ["Seed:AdminEmployeeCode"] = "ADM-0001",
        };

        configure?.Invoke(_settings);

        // WebApplicationFactory applies ConfigureAppConfiguration after the Program's top-level
        // statements have already read builder.Configuration. Environment variables are part of the
        // configuration from WebApplication.CreateBuilder onward, so each factory applies its
        // isolated settings there and restores the previous process values on dispose.
        foreach (var (key, value) in _settings)
        {
            var variableName = key.Replace(":", "__", StringComparison.Ordinal);
            var previousValue = Environment.GetEnvironmentVariable(variableName);
            _environmentChanges.Add((variableName, previousValue));
            Environment.SetEnvironmentVariable(variableName, value);
        }
    }

    public string DatabaseName { get; }

    public string ConnectionString { get; }

    public FakeAccountEmailSender EmailSender { get; }

    public static string BuildConnectionString(string? databaseName)
    {
        var configured = Environment.GetEnvironmentVariable("SERVICEDESK_TEST_SQL");
        var baseConnectionString = string.IsNullOrWhiteSpace(configured)
            ? "Server=(localdb)\\MSSQLLocalDB;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"
            : configured;

        var builder = new SqlConnectionStringBuilder(baseConnectionString)
        {
            InitialCatalog = databaseName ?? "master",
            TrustServerCertificate = true,
            MultipleActiveResultSets = true,
        };

        return builder.ConnectionString;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(_settings);
        });
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAccountEmailSender>();
            services.AddSingleton<IAccountEmailSender>(EmailSender);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (_environmentRestored)
        {
            return;
        }

        foreach (var (name, previousValue) in _environmentChanges)
        {
            Environment.SetEnvironmentVariable(name, previousValue);
        }

        _environmentRestored = true;
    }

    public async Task DropDatabaseAsync()
    {
        SqlConnection.ClearAllPools();
        var masterConnectionString = BuildConnectionString("master");

        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                await using var connection = new SqlConnection(masterConnectionString);
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText =
                    $"""
                    IF DB_ID(N'{DatabaseName}') IS NOT NULL
                    BEGIN
                        ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                        DROP DATABASE [{DatabaseName}];
                    END
                    """;
                await command.ExecuteNonQueryAsync();
                return;
            }
            catch (SqlException) when (attempt < 4)
            {
                await Task.Delay(300);
            }
        }
    }
}
