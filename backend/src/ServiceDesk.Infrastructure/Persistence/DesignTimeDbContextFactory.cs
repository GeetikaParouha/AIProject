using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ServiceDesk.Infrastructure.Persistence;

/// <summary>
/// Lets <c>dotnet ef</c> build the model without booting the API host or needing runtime secrets.
/// The connection string is only used to select the SQL Server provider when scaffolding migrations.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ServiceDeskDbContext>
{
    public ServiceDeskDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__ServiceDesk")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=ServiceDesk_Design;Trusted_Connection=True;TrustServerCertificate=True";

        var options = new DbContextOptionsBuilder<ServiceDeskDbContext>()
            .UseSqlServer(
                connectionString,
                sqlServer => sqlServer.MigrationsAssembly(typeof(ServiceDeskDbContext).Assembly.FullName))
            .Options;

        return new ServiceDeskDbContext(options);
    }
}
