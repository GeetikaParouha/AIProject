using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ServiceDesk.Application.Common.Authorization;
using ServiceDesk.Application.Common.Interfaces;
using ServiceDesk.Domain.Departments;
using ServiceDesk.Domain.Employees;
using ServiceDesk.Domain.Security;
using ServiceDesk.Infrastructure.Identity;

namespace ServiceDesk.Infrastructure.Persistence;

public sealed class DatabaseInitializer(
    ServiceDeskDbContext dbContext,
    RoleManager<IdentityRole<Guid>> roleManager,
    UserManager<ApplicationUser> userManager,
    IConfiguration configuration,
    IClock clock,
    ILogger<DatabaseInitializer> logger)
{
    private static readonly (string Code, string Name)[] SeedDepartments =
    [
        ("ENG", "Engineering"),
        ("FIN", "Finance"),
        ("HR", "Human Resources"),
    ];

    public async Task InitializeAsync(
        bool applyMigrations,
        bool seedLocalAccounts,
        CancellationToken cancellationToken = default)
    {
        if (applyMigrations)
        {
            await dbContext.Database.MigrateAsync(cancellationToken);
        }

        await EnsureRolesAsync(cancellationToken);
        await EnsurePermissionsAsync(cancellationToken);

        if (seedLocalAccounts)
        {
            await SeedLocalAccountsAsync(cancellationToken);
        }
    }

    private async Task EnsureRolesAsync(CancellationToken cancellationToken)
    {
        foreach (var roleName in AppRoles.All)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var result = await roleManager.CreateAsync(new IdentityRole<Guid>
            {
                Id = Guid.NewGuid(),
                Name = roleName,
            });

            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not seed role '{roleName}': {string.Join(", ", result.Errors.Select(error => error.Code))}");
            }
        }
    }

    private async Task EnsurePermissionsAsync(CancellationToken cancellationToken)
    {
        var existing = await dbContext.Permissions.ToListAsync(cancellationToken);

        foreach (var definition in AppPermissions.Catalog)
        {
            var permission = existing.SingleOrDefault(candidate => candidate.Code == definition.Code);

            if (permission is null)
            {
                dbContext.Permissions.Add(new Permission
                {
                    Code = definition.Code,
                    Description = definition.Description,
                    IsActive = true,
                });
            }
            else
            {
                permission.Description = definition.Description;
                permission.IsActive = true;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedLocalAccountsAsync(CancellationToken cancellationToken)
    {
        var adminEmail = configuration["Seed:AdminEmail"]?.Trim();
        var adminPassword = configuration["Seed:AdminPassword"];

        if (string.IsNullOrWhiteSpace(adminEmail) || string.IsNullOrWhiteSpace(adminPassword))
        {
            throw new InvalidOperationException(
                "Seed:Enabled requires Seed:AdminEmail and Seed:AdminPassword to be supplied at runtime (for example through user secrets or environment variables).");
        }

        var now = clock.UtcNow;

        foreach (var (code, name) in SeedDepartments)
        {
            if (await dbContext.Departments.AnyAsync(department => department.Code == code, cancellationToken))
            {
                continue;
            }

            dbContext.Departments.Add(new Department
            {
                Code = code,
                Name = name,
                IsActive = true,
                CreatedAtUtc = now,
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (await userManager.FindByEmailAsync(adminEmail) is not null)
        {
            logger.LogInformation("Development seed skipped because the administrator account already exists.");
            return;
        }

        var departmentCode = configuration["Seed:AdminDepartmentCode"] ?? "ENG";
        var department = await dbContext.Departments
            .SingleOrDefaultAsync(candidate => candidate.Code == departmentCode, cancellationToken)
            ?? throw new InvalidOperationException($"Seed department '{departmentCode}' does not exist.");

        var fullName = configuration["Seed:AdminFullName"] ?? "ServiceDesk Administrator";
        var employeeCode = configuration["Seed:AdminEmployeeCode"] ?? "ADM-0001";

        if (await dbContext.EmployeeProfiles.AnyAsync(profile => profile.EmployeeCode == employeeCode, cancellationToken))
        {
            throw new InvalidOperationException($"Seed employee code '{employeeCode}' is already in use.");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = adminEmail,
            Email = adminEmail,
            EmailConfirmed = true,
            IsActive = true,
            SecurityVersion = 1,
            LockoutEnabled = true,
            CreatedAtUtc = now,
        };

        var createResult = await userManager.CreateAsync(user, adminPassword);
        if (!createResult.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            throw new InvalidOperationException(
                $"Seed administrator could not be created: {string.Join(", ", createResult.Errors.Select(error => error.Code))}");
        }

        var roleResult = await userManager.AddToRoleAsync(user, AppRoles.Administrator);
        if (!roleResult.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            throw new InvalidOperationException(
                $"Seed administrator role could not be assigned: {string.Join(", ", roleResult.Errors.Select(error => error.Code))}");
        }

        dbContext.EmployeeProfiles.Add(new EmployeeProfile
        {
            UserId = user.Id,
            FullName = fullName,
            EmployeeCode = employeeCode,
            DepartmentId = department.DepartmentId,
            CreatedAtUtc = now,
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("Development seed created the administrator account and baseline departments.");
    }
}
