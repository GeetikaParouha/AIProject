using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ServiceDesk.Application.Common.Authorization;
using ServiceDesk.Application.Common.Interfaces;
using ServiceDesk.Domain.Audit;
using ServiceDesk.Domain.Departments;
using ServiceDesk.Domain.Employees;
using ServiceDesk.Domain.Identity;
using ServiceDesk.Domain.Notifications;
using ServiceDesk.Domain.Security;
using ServiceDesk.Infrastructure.Common;
using ServiceDesk.Infrastructure.Identity;
using ServiceDesk.Infrastructure.Persistence;
using ServiceDesk.IntegrationTests.Support;

namespace ServiceDesk.IntegrationTests;

public sealed class PersistenceConstraintTests(PersistenceApiFixture fixture)
    : SqlApiTestBase(fixture), IClassFixture<PersistenceApiFixture>
{

    [Fact]
    public async Task Reference_roles_permissions_and_development_seed_are_idempotent()
    {
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
            await initializer.InitializeAsync(applyMigrations: false, seedLocalAccounts: true);
            await initializer.InitializeAsync(applyMigrations: false, seedLocalAccounts: true);
        }

        var state = await WithDbContextAsync(async dbContext => new
        {
            Roles = await dbContext.Roles.AsNoTracking().Select(role => role.Name!).OrderBy(name => name).ToListAsync(),
            Permissions = await dbContext.Permissions.AsNoTracking().Select(permission => permission.Code).OrderBy(code => code).ToListAsync(),
            Departments = await dbContext.Departments.AsNoTracking().Select(department => department.Code).OrderBy(code => code).ToListAsync(),
            Users = await dbContext.Users.AsNoTracking().CountAsync(),
            Profiles = await dbContext.EmployeeProfiles.AsNoTracking().CountAsync(),
            Administrators = await (
                    from userRole in dbContext.UserRoles.AsNoTracking()
                    join role in dbContext.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                    where role.Name == AppRoles.Administrator
                    select userRole.UserId)
                .CountAsync(),
        });

        Assert.Equal(
            AppRoles.All.OrderBy(role => role, StringComparer.Ordinal),
            state.Roles);
        Assert.Equal(
            AppPermissions.Catalog.Select(permission => permission.Code).OrderBy(code => code, StringComparer.Ordinal),
            state.Permissions);
        Assert.Equal(["ENG", "FIN", "HR"], state.Departments);
        Assert.Equal(1, state.Users);
        Assert.Equal(1, state.Profiles);
        Assert.Equal(1, state.Administrators);
    }

    [Fact]
    public async Task Sql_constraints_reject_duplicate_keys_check_violations_and_invalid_foreign_keys()
    {
        var admin = await LoginAsAdminAsync();
        var adminId = Guid.Parse(admin.Payload.GetProperty("user").GetProperty("id").GetString()!);

        var duplicateDepartment = await CaptureSqlFailureAsync(async dbContext =>
        {
            dbContext.Departments.Add(new Department
            {
                Code = "ENG",
                Name = "Duplicate Engineering",
                CreatedAtUtc = DateTime.UtcNow,
            });
            await dbContext.SaveChangesAsync();
        });
        Assert.Contains(duplicateDepartment.Number, new[] { 2601, 2627 });

        var duplicateEmployeeCode = await CaptureSqlFailureAsync(async dbContext =>
        {
            var user = NewUser("duplicate.code@servicedesk.test", "Duplicate Code");
            dbContext.Users.Add(user);
            await dbContext.SaveChangesAsync();

            var engineeringId = await dbContext.Departments
                .Where(department => department.Code == "ENG")
                .Select(department => department.DepartmentId)
                .SingleAsync();
            dbContext.EmployeeProfiles.Add(new EmployeeProfile
            {
                UserId = user.Id,
                EmployeeCode = "ADM-0001",
                FullName = "Duplicate Code",
                DepartmentId = engineeringId,
                CreatedAtUtc = DateTime.UtcNow,
            });
            await dbContext.SaveChangesAsync();
        });
        Assert.Contains(duplicateEmployeeCode.Number, new[] { 2601, 2627 });

        var checkConstraint = await CaptureSqlFailureAsync(async dbContext =>
        {
            var permission = await dbContext.Permissions.FirstAsync();
            permission.Code = string.Empty;
            await dbContext.SaveChangesAsync();
        });
        Assert.Equal(547, checkConstraint.Number);

        var securityVersionCheck = await CaptureSqlFailureAsync(async dbContext =>
        {
            var user = await dbContext.Users.SingleAsync(candidate => candidate.Id == adminId);
            user.SecurityVersion = 0;
            await dbContext.SaveChangesAsync();
        });
        Assert.Equal(547, securityVersionCheck.Number);

        var actorKindCheck = await CaptureSqlFailureAsync(async dbContext =>
        {
            dbContext.AuditLogs.Add(new AuditLog
            {
                ActorKind = "Robot",
                EntityType = "User",
                EntityId = adminId.ToString(),
                Action = "InvalidActor",
                OccurredAtUtc = DateTime.UtcNow,
            });
            await dbContext.SaveChangesAsync();
        });
        Assert.Equal(547, actorKindCheck.Number);

        var outboxStatusCheck = await CaptureSqlFailureAsync(async dbContext =>
        {
            dbContext.OutboxMessages.Add(NewOutbox("event-1", "Bogus"));
            await dbContext.SaveChangesAsync();
        });
        Assert.Equal(547, outboxStatusCheck.Number);

        var duplicateOutboxKey = await CaptureSqlFailureAsync(async dbContext =>
        {
            dbContext.OutboxMessages.Add(NewOutbox("same-event", OutboxMessage.StatusPending));
            await dbContext.SaveChangesAsync();

            dbContext.OutboxMessages.Add(NewOutbox("same-event", OutboxMessage.StatusPending));
            await dbContext.SaveChangesAsync();
        });
        Assert.Contains(duplicateOutboxKey.Number, new[] { 2601, 2627 });

        var duplicateRefreshHash = await CaptureSqlFailureAsync(async dbContext =>
        {
            var hash = Enumerable.Repeat((byte)7, 32).ToArray();
            var now = DateTime.UtcNow;
            dbContext.RefreshTokens.Add(new RefreshToken
            {
                TokenId = Guid.NewGuid(),
                UserId = adminId,
                TokenHash = hash,
                FamilyId = Guid.NewGuid(),
                CreatedAtUtc = now,
                ExpiresAtUtc = now.AddDays(1),
            });
            await dbContext.SaveChangesAsync();

            dbContext.RefreshTokens.Add(new RefreshToken
            {
                TokenId = Guid.NewGuid(),
                UserId = adminId,
                TokenHash = hash,
                FamilyId = Guid.NewGuid(),
                CreatedAtUtc = now,
                ExpiresAtUtc = now.AddDays(1),
            });
            await dbContext.SaveChangesAsync();
        });
        Assert.Contains(duplicateRefreshHash.Number, new[] { 2601, 2627 });

        var missingDepartment = await CaptureSqlFailureAsync(async dbContext =>
        {
            var user = NewUser("no.department@servicedesk.test", "No Department");
            dbContext.Users.Add(user);
            await dbContext.SaveChangesAsync();

            dbContext.EmployeeProfiles.Add(new EmployeeProfile
            {
                UserId = user.Id,
                EmployeeCode = "EMP-NODEPT",
                FullName = "No Department",
                DepartmentId = 987654321,
                CreatedAtUtc = DateTime.UtcNow,
            });
            await dbContext.SaveChangesAsync();
        });
        Assert.Equal(547, missingDepartment.Number);
    }

    [Fact]
    public async Task Rowversion_detects_concurrent_updates_to_mutable_master_data()
    {
        await using var firstScope = Factory.Services.CreateAsyncScope();
        await using var secondScope = Factory.Services.CreateAsyncScope();
        var firstContext = firstScope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();
        var secondContext = secondScope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();

        var firstCopy = await firstContext.Departments.SingleAsync(department => department.Code == "HR");
        var secondCopy = await secondContext.Departments.SingleAsync(department => department.Code == "HR");
        var originalVersion = firstCopy.RowVersion.ToArray();

        firstCopy.Name = "People Operations";
        await firstContext.SaveChangesAsync();
        Assert.NotEqual(originalVersion, firstCopy.RowVersion);

        secondCopy.Name = "Human Resources Updated";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => secondContext.SaveChangesAsync());
    }

    [Fact]
    public async Task Outbox_email_sender_stores_only_minimal_non_secret_event_data()
    {
        var admin = await LoginAsAdminAsync();
        var adminId = Guid.Parse(admin.Payload.GetProperty("user").GetProperty("id").GetString()!);
        const string token = "single-use-reset-token-that-must-not-be-persisted";

        await WithDbContextAsync(async dbContext =>
        {
            var sender = new OutboxAccountEmailSender(dbContext, new SystemClock());
            await sender.SendInvitationAsync(
                new AccountInvitation(adminId, "invitee@servicedesk.test", "Invited Person", token),
                CancellationToken.None);
            await dbContext.SaveChangesAsync();
        });

        var message = await WithDbContextAsync(dbContext =>
            dbContext.OutboxMessages.AsNoTracking().SingleAsync());

        Assert.Equal("UserInvited", message.EventType);
        Assert.Equal(adminId.ToString(), message.EntityId);
        Assert.Equal(OutboxMessage.StatusPending, message.Status);
        Assert.Equal(0, message.Attempts);
        Assert.True(message.NextAttemptUtc <= DateTime.UtcNow.AddSeconds(1));

        var payload = message.MinimalPayloadJson;
        Assert.Contains(adminId.ToString(), payload, StringComparison.Ordinal);
        Assert.DoesNotContain("invitee@servicedesk.test", payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Invited Person", payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(token, payload, StringComparison.Ordinal);
        Assert.DoesNotContain(token, message.EventKey, StringComparison.Ordinal);
    }

    private async Task<SqlException> CaptureSqlFailureAsync(Func<ServiceDeskDbContext, Task> action)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => action(dbContext));
        return Assert.IsType<SqlException>(exception.InnerException);
    }

    private static ApplicationUser NewUser(string email, string fullName) =>
        new()
        {
            Id = Guid.NewGuid(),
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            IsActive = true,
            SecurityVersion = 1,
            LockoutEnabled = true,
            CreatedAtUtc = DateTime.UtcNow,
        };

    private static OutboxMessage NewOutbox(string eventKey, string status) =>
        new()
        {
            EventId = Guid.NewGuid(),
            EventKey = eventKey,
            EventType = "TestEvent",
            EntityId = Guid.NewGuid().ToString(),
            MinimalPayloadJson = "{}",
            Attempts = 0,
            Status = status,
            NextAttemptUtc = DateTime.UtcNow,
            CreatedAtUtc = DateTime.UtcNow,
        };
}
