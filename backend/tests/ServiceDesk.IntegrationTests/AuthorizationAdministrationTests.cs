using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ServiceDesk.API.Authorization;
using ServiceDesk.Application.Common.Authorization;
using ServiceDesk.Application.Features.Administration.Roles;
using ServiceDesk.Domain.Audit;
using ServiceDesk.IntegrationTests.Support;

namespace ServiceDesk.IntegrationTests;

public sealed class AuthorizationAdministrationTests(AuthorizationApiFixture fixture)
    : SqlApiTestBase(fixture), IClassFixture<AuthorizationApiFixture>
{
    private const string Password = "Staff!Passw0rd-2026";

    [Fact]
    public async Task Employee_cannot_call_administration_endpoints_or_change_roles()
    {
        var admin = await LoginAsAdminAsync();
        var adminId = admin.Payload.GetProperty("user").GetProperty("id").GetString()!;
        var roles = await GetRolesAsync(admin.Client);
        var permissions = await GetPermissionsAsync(admin.Client);
        var adminRoleId = roles.Single(role => role.Name == AppRoles.Administrator).Id;
        var auditPermissionId = permissions.Single(permission => permission.Code == AppPermissions.AuditRead).Id;
        var departmentId = await GetDepartmentIdAsync();

        var employee = await ProvisionAndLoginAsync(
            admin.Client,
            "employee.guard@servicedesk.test",
            "Erin Employee",
            "EMP-1001",
            Password,
            AppRoles.Employee);

        using (var list = await employee.Client.GetAsync("/api/v1/users"))
        {
            await ApiAssertions.AssertProblemAsync(list, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        using (var create = await employee.Client.PostAsync(
                   "/api/v1/users",
                   new
                   {
                       email = "forbidden.create@servicedesk.test",
                       fullName = "Forbidden Person",
                       employeeCode = "EMP-9999",
                       departmentId = departmentId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                       roleIds = new[] { adminRoleId },
                   }))
        {
            await ApiAssertions.AssertProblemAsync(create, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        using (var update = await employee.Client.PutAsync(
                   $"/api/v1/users/{adminId}",
                   new
                   {
                       fullName = "Hijacked",
                       employeeCode = "ADM-0001",
                       departmentId = departmentId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                       roleIds = new[] { adminRoleId },
                   }))
        {
            await ApiAssertions.AssertProblemAsync(update, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        using (var status = await employee.Client.PatchAsync(
                   $"/api/v1/users/{adminId}/status",
                   new { isActive = false }))
        {
            await ApiAssertions.AssertProblemAsync(status, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        using (var revoke = await employee.Client.PostAsync($"/api/v1/users/{adminId}/revoke-sessions"))
        {
            await ApiAssertions.AssertProblemAsync(revoke, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        using (var roleList = await employee.Client.GetAsync("/api/v1/roles"))
        {
            await ApiAssertions.AssertProblemAsync(roleList, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        using (var permissionList = await employee.Client.GetAsync("/api/v1/permissions"))
        {
            await ApiAssertions.AssertProblemAsync(permissionList, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        using (var roleUpdate = await employee.Client.PutAsync(
                   $"/api/v1/roles/{adminRoleId}/permissions",
                   new { permissionIds = new[] { auditPermissionId } }))
        {
            await ApiAssertions.AssertProblemAsync(roleUpdate, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        using (var noToken = new TestApiClient(Factory))
        using (var listWithoutToken = await noToken.GetAsync("/api/v1/users"))
        {
            await ApiAssertions.AssertProblemAsync(listWithoutToken, HttpStatusCode.Unauthorized, "AUTH_UNAUTHENTICATED");
        }

        using (var forged = new TestApiClient(Factory) { AccessToken = "not.a.valid.token" })
        using (var listWithForgedToken = await forged.GetAsync("/api/v1/users"))
        {
            await ApiAssertions.AssertProblemAsync(listWithForgedToken, HttpStatusCode.Unauthorized, "AUTH_UNAUTHENTICATED");
        }

        var state = await WithDbContextAsync(async dbContext => new
        {
            ForbiddenUserExists = await dbContext.Users.AnyAsync(user => user.Email == "forbidden.create@servicedesk.test"),
            Admin = await dbContext.Users
                .Where(user => user.Id == Guid.Parse(adminId))
                .Select(user => new { user.IsActive, user.SecurityVersion })
                .SingleAsync(),
            AdminIsAdministrator = await (
                    from userRole in dbContext.UserRoles
                    join role in dbContext.Roles on userRole.RoleId equals role.Id
                    where userRole.UserId == Guid.Parse(adminId) && role.Name == AppRoles.Administrator
                    select role.Id)
                .AnyAsync(),
            AdminRolePermissionCount = await dbContext.RolePermissions
                .CountAsync(rolePermission => rolePermission.RoleId == Guid.Parse(adminRoleId)),
        });

        Assert.False(state.ForbiddenUserExists);
        Assert.True(state.Admin.IsActive);
        Assert.Equal(1, state.Admin.SecurityVersion);
        Assert.True(state.AdminIsAdministrator);
        Assert.Equal(0, state.AdminRolePermissionCount);
    }

    [Fact]
    public async Task Admin_user_listing_uses_string_ids_allowlisted_sort_and_parameterized_search()
    {
        var admin = await LoginAsAdminAsync();
        await ProvisionUserAsync(
            admin.Client,
            "emma.employee@servicedesk.test",
            "Emma Employee",
            "EMP-2001",
            Password,
            AppRoles.Employee);
        await ProvisionUserAsync(
            admin.Client,
            "sam.support@servicedesk.test",
            "Sam Support",
            "EMP-2002",
            Password,
            AppRoles.SupportAgent);

        using (var list = await admin.Client.GetAsync(
                   "/api/v1/users?page=1&pageSize=1&sort=email&direction=asc"))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.Equal("application/json", list.Content.Headers.ContentType?.MediaType);
            var payload = await list.ReadJsonAsync();
            Assert.Equal(1, payload.GetProperty("page").GetInt32());
            Assert.Equal(1, payload.GetProperty("pageSize").GetInt32());
            Assert.Equal(3, payload.GetProperty("totalRecords").GetInt32());
            Assert.Equal(3, payload.GetProperty("totalPages").GetInt32());
            var items = payload.GetProperty("items");
            Assert.Equal(1, items.GetArrayLength());

            var first = items[0];
            Assert.Equal("admin@servicedesk.test", first.GetProperty("email").GetString());
            Assert.Equal(JsonValueKind.String, first.GetProperty("id").ValueKind);
            Assert.Equal(JsonValueKind.String, first.GetProperty("employeeId").ValueKind);
            Assert.Equal(JsonValueKind.String, first.GetProperty("department").GetProperty("id").ValueKind);
            Assert.Equal(JsonValueKind.String, first.GetProperty("roles")[0].GetProperty("id").ValueKind);

            var raw = first.GetRawText();
            Assert.DoesNotContain("password", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("securityStamp", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("concurrencyStamp", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("refreshToken", raw, StringComparison.OrdinalIgnoreCase);
        }

        using (var search = await admin.Client.GetAsync("/api/v1/users?search=Sam%20Support"))
        {
            Assert.Equal(HttpStatusCode.OK, search.StatusCode);
            var payload = await search.ReadJsonAsync();
            Assert.Equal(1, payload.GetProperty("totalRecords").GetInt32());
            Assert.Equal("sam.support@servicedesk.test", payload.GetProperty("items")[0].GetProperty("email").GetString());
        }

        using (var injection = await admin.Client.GetAsync("/api/v1/users?search=%27%20OR%201%3D1%20--"))
        {
            Assert.Equal(HttpStatusCode.OK, injection.StatusCode);
            var payload = await injection.ReadJsonAsync();
            Assert.Equal(0, payload.GetProperty("totalRecords").GetInt32());
            Assert.Empty(payload.GetProperty("items").EnumerateArray());
        }

        var maliciousSorts = new[]
        {
            "email%3BDROP%20TABLE%20AspNetUsers",
            "email%20DESC",
            "passwordHash",
        };

        foreach (var sort in maliciousSorts)
        {
            using var response = await admin.Client.GetAsync($"/api/v1/users?sort={sort}");
            var problem = await ApiAssertions.AssertProblemAsync(
                response,
                HttpStatusCode.BadRequest,
                "VALIDATION_FAILED");
            Assert.True(problem.GetProperty("errors").TryGetProperty("sort", out _));
        }

        foreach (var query in new[] { "page=0", "pageSize=101", "direction=sideways" })
        {
            using var response = await admin.Client.GetAsync($"/api/v1/users?{query}");
            await ApiAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        }

        using (var stillHealthy = await admin.Client.GetAsync("/api/v1/users?sort=email&direction=asc&pageSize=100"))
        {
            Assert.Equal(HttpStatusCode.OK, stillHealthy.StatusCode);
            var payload = await stillHealthy.ReadJsonAsync();
            Assert.Equal(3, payload.GetProperty("totalRecords").GetInt32());
            var emails = payload.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("email").GetString()!)
                .ToArray();
            Assert.Equal(
                ["admin@servicedesk.test", "emma.employee@servicedesk.test", "sam.support@servicedesk.test"],
                emails);
        }

        using (var missing = await admin.Client.GetAsync($"/api/v1/users/{Guid.NewGuid()}"))
        {
            await ApiAssertions.AssertProblemAsync(missing, HttpStatusCode.NotFound, "USER_NOT_FOUND");
        }
    }

    [Fact]
    public async Task Api_json_encoding_escapes_html_in_user_supplied_text()
    {
        var admin = await LoginAsAdminAsync();
        await ProvisionUserAsync(
            admin.Client,
            "encoding.case@servicedesk.test",
            "<script>alert('x')</script>",
            "EMP-2101",
            Password,
            AppRoles.Employee);

        using var response = await admin.Client.GetAsync("/api/v1/users?search=script&sort=email&direction=asc");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("<script>", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\\u003Cscript\\u003E", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Admin_create_returns_location_and_rejects_conflicts_and_invalid_input()
    {
        var admin = await LoginAsAdminAsync();
        var roles = await GetRolesAsync(admin.Client);
        var employeeRoleId = roles.Single(role => role.Name == AppRoles.Employee).Id;
        var engId = await GetDepartmentIdAsync("ENG");
        var finId = await GetDepartmentIdAsync("FIN");

        var createBody = new
        {
            email = "create.check@servicedesk.test",
            fullName = "Cora Create",
            employeeCode = "EMP-3001",
            departmentId = engId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            roleIds = new[] { employeeRoleId },
        };

        using (var created = await admin.Client.PostAsync("/api/v1/users", createBody))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var payload = await created.ReadJsonAsync();
            var userId = payload.GetProperty("id").GetString();
            Assert.Equal($"/api/v1/users/{userId}", created.Headers.Location?.OriginalString);
            Assert.Equal("ENG", payload.GetProperty("department").GetProperty("code").GetString());
            Assert.True(payload.GetProperty("isActive").GetBoolean());
        }

        using (var duplicateEmail = await admin.Client.PostAsync("/api/v1/users", new
        {
            email = "CREATE.CHECK@servicedesk.test",
            fullName = "Duplicate Email",
            employeeCode = "EMP-3002",
            departmentId = engId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            roleIds = new[] { employeeRoleId },
        }))
        {
            await ApiAssertions.AssertProblemAsync(duplicateEmail, HttpStatusCode.Conflict, "USER_EMAIL_TAKEN");
        }

        using (var duplicateCode = await admin.Client.PostAsync("/api/v1/users", new
        {
            email = "different.email@servicedesk.test",
            fullName = "Duplicate Code",
            employeeCode = "EMP-3001",
            departmentId = engId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            roleIds = new[] { employeeRoleId },
        }))
        {
            await ApiAssertions.AssertProblemAsync(duplicateCode, HttpStatusCode.Conflict, "EMPLOYEE_CODE_TAKEN");
        }

        using (var unknownDepartment = await admin.Client.PostAsync("/api/v1/users", new
        {
            email = "unknown.department@servicedesk.test",
            fullName = "No Department",
            employeeCode = "EMP-3003",
            departmentId = "999999",
            roleIds = new[] { employeeRoleId },
        }))
        {
            var problem = await ApiAssertions.AssertProblemAsync(
                unknownDepartment,
                HttpStatusCode.BadRequest,
                "VALIDATION_FAILED");
            Assert.True(problem.GetProperty("errors").TryGetProperty("departmentId", out _));
        }

        using (var unknownRole = await admin.Client.PostAsync("/api/v1/users", new
        {
            email = "unknown.role@servicedesk.test",
            fullName = "No Role",
            employeeCode = "EMP-3004",
            departmentId = finId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            roleIds = new[] { Guid.NewGuid().ToString() },
        }))
        {
            var problem = await ApiAssertions.AssertProblemAsync(
                unknownRole,
                HttpStatusCode.BadRequest,
                "VALIDATION_FAILED");
            Assert.True(problem.GetProperty("errors").TryGetProperty("roleIds", out _));
        }

        using (var invalidPayload = await admin.Client.PostAsync("/api/v1/users", new
        {
            email = "not-an-email",
            fullName = "A",
            employeeCode = "!!",
            departmentId = "",
            roleIds = Array.Empty<string>(),
        }))
        {
            await ApiAssertions.AssertProblemAsync(invalidPayload, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        }

        var auditLogs = await WithDbContextAsync(dbContext =>
            dbContext.AuditLogs
                .AsNoTracking()
                .Where(log => log.EntityType == "User" && log.Action == "UserCreated")
                .ToListAsync());
        var createdAudit = Assert.Single(auditLogs);
        Assert.Equal("Active", createdAudit.ToState);
        Assert.DoesNotContain("password", createdAudit.SafeMetadataJson ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", createdAudit.SafeMetadataJson ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(AuditLog.ActorKindUser, createdAudit.ActorKind);
        Assert.False(string.IsNullOrWhiteSpace(createdAudit.TraceId));
    }

    [Fact]
    public async Task Admin_can_update_users_and_role_changes_invalidate_existing_sessions()
    {
        var admin = await LoginAsAdminAsync();
        var roles = await GetRolesAsync(admin.Client);
        var employeeRoleId = roles.Single(role => role.Name == AppRoles.Employee).Id;
        var supportRoleId = roles.Single(role => role.Name == AppRoles.SupportAgent).Id;
        var finId = await GetDepartmentIdAsync("FIN");

        var employee = await ProvisionUserAsync(
            admin.Client,
            "update.case@servicedesk.test",
            "Uma Update",
            "EMP-4001",
            Password,
            AppRoles.Employee);
        var session = await LoginAsync(employee.Email, employee.Password);
        var versionBeforeUpdate = await WithDbContextAsync(dbContext =>
            dbContext.Users.AsNoTracking()
                .Where(user => user.Id == Guid.Parse(employee.UserId))
                .Select(user => user.SecurityVersion)
                .SingleAsync());

        using (var update = await admin.Client.PutAsync(
                   $"/api/v1/users/{employee.UserId}",
                   new
                   {
                       fullName = "Uma Updated",
                       employeeCode = "EMP-4001A",
                       departmentId = finId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                       roleIds = new[] { employeeRoleId, supportRoleId },
                   }))
        {
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            var payload = await update.ReadJsonAsync();
            Assert.Equal("Uma Updated", payload.GetProperty("fullName").GetString());
            Assert.Equal("EMP-4001A", payload.GetProperty("employeeCode").GetString());
            Assert.Equal("FIN", payload.GetProperty("department").GetProperty("code").GetString());
            var roleNames = payload.GetProperty("roles").EnumerateArray()
                .Select(role => role.GetProperty("name").GetString()!)
                .ToArray();
            Assert.Equal([AppRoles.Employee, AppRoles.SupportAgent], roleNames);
        }

        using (var staleSession = await session.Client.GetAsync("/api/v1/auth/me"))
        {
            await ApiAssertions.AssertProblemAsync(staleSession, HttpStatusCode.Unauthorized, "AUTH_UNAUTHENTICATED");
        }

        var storedTokensRevoked = await WithDbContextAsync(async dbContext =>
        {
            var userId = Guid.Parse(employee.UserId);
            var tokens = await dbContext.RefreshTokens.AsNoTracking().Where(token => token.UserId == userId).ToListAsync();
            var user = await dbContext.Users.AsNoTracking().SingleAsync(candidate => candidate.Id == userId);
            return (AllRevoked: tokens.Count > 0 && tokens.All(token => token.RevokedAtUtc != null), user.SecurityVersion);
        });
        Assert.True(storedTokensRevoked.AllRevoked);
        Assert.Equal(versionBeforeUpdate + 1, storedTokensRevoked.SecurityVersion);

        var fresh = await LoginAsync(employee.Email, employee.Password);
        var freshRoles = fresh.Payload.GetProperty("user").GetProperty("roles").EnumerateArray()
            .Select(role => role.GetString()!)
            .ToArray();
        Assert.Equal([AppRoles.Employee, AppRoles.SupportAgent], freshRoles);

        var updateAudit = await WithDbContextAsync(dbContext =>
            dbContext.AuditLogs
                .AsNoTracking()
                .SingleAsync(log => log.EntityId == employee.UserId && log.Action == "UserUpdated"));
        Assert.Contains(AppRoles.SupportAgent, updateAudit.SafeMetadataJson ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, updateAudit.SafeMetadataJson ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Admin_can_deactivate_reactivate_and_revoke_sessions_with_audit()
    {
        var admin = await LoginAsAdminAsync();
        var employee = await ProvisionUserAsync(
            admin.Client,
            "session.case@servicedesk.test",
            "Sofia Session",
            "EMP-5001",
            Password,
            AppRoles.Employee);
        var session = await LoginAsync(employee.Email, employee.Password);
        var savedRefresh = session.Client.RefreshCookie!;
        var savedCsrf = session.Client.CsrfToken!;

        using (var revoke = await admin.Client.PostAsync($"/api/v1/users/{employee.UserId}/revoke-sessions"))
        {
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        }

        using (var afterRevoke = await session.Client.GetAsync("/api/v1/auth/me"))
        {
            await ApiAssertions.AssertProblemAsync(afterRevoke, HttpStatusCode.Unauthorized, "AUTH_UNAUTHENTICATED");
        }

        var rawClient = new TestApiClient(Factory, handleCookies: false);
        using (var refreshAfterRevoke = await rawClient.PostAsync(
                   "/api/v1/auth/refresh",
                   origin: ServiceDeskTestFactory.AllowedOrigin,
                   attachCsrf: true,
                   csrfToken: savedCsrf,
                   cookieHeader: $"sd_refresh={savedRefresh}; sd_csrf={savedCsrf}"))
        {
            await ApiAssertions.AssertProblemAsync(
                refreshAfterRevoke,
                HttpStatusCode.Unauthorized,
                "AUTH_INVALID_REFRESH_TOKEN");
        }

        using (var deactivate = await admin.Client.PatchAsync(
                   $"/api/v1/users/{employee.UserId}/status",
                   new { isActive = false }))
        {
            Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
            var payload = await deactivate.ReadJsonAsync();
            Assert.False(payload.GetProperty("isActive").GetBoolean());
        }

        using (var loginWhileInactive = await rawClient.PostAsync(
                   "/api/v1/auth/login",
                   new { email = employee.Email, password = employee.Password }))
        {
            await ApiAssertions.AssertProblemAsync(
                loginWhileInactive,
                HttpStatusCode.Unauthorized,
                "AUTH_INVALID_CREDENTIALS");
        }

        using (var reactivate = await admin.Client.PatchAsync(
                   $"/api/v1/users/{employee.UserId}/status",
                   new { isActive = true }))
        {
            Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);
            var payload = await reactivate.ReadJsonAsync();
            Assert.True(payload.GetProperty("isActive").GetBoolean());
        }

        var fresh = await LoginAsync(employee.Email, employee.Password);
        Assert.NotEmpty(fresh.AccessToken);

        var actions = await WithDbContextAsync(dbContext =>
            dbContext.AuditLogs
                .AsNoTracking()
                .Where(log => log.EntityId == employee.UserId)
                .Select(log => log.Action)
                .ToListAsync());
        Assert.Contains("UserSessionsRevoked", actions);
        Assert.Contains("UserDeactivated", actions);
        Assert.Contains("UserActivated", actions);
    }

    [Fact]
    public async Task Last_active_administrator_cannot_be_deactivated_or_lose_admin_role()
    {
        var admin = await LoginAsAdminAsync();
        var adminId = admin.Payload.GetProperty("user").GetProperty("id").GetString()!;
        var roles = await GetRolesAsync(admin.Client);
        var adminRoleId = roles.Single(role => role.Name == AppRoles.Administrator).Id;
        var employeeRoleId = roles.Single(role => role.Name == AppRoles.Employee).Id;
        var engId = await GetDepartmentIdAsync("ENG");

        using (var deactivateSelf = await admin.Client.PatchAsync(
                   $"/api/v1/users/{adminId}/status",
                   new { isActive = false }))
        {
            await ApiAssertions.AssertProblemAsync(
                deactivateSelf,
                HttpStatusCode.Conflict,
                "LAST_ADMIN_PROTECTED");
        }

        var removeOwnAdminRole = new
        {
            fullName = "Ada Administrator",
            employeeCode = "ADM-0001",
            departmentId = engId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            roleIds = new[] { employeeRoleId },
        };

        using (var removeRole = await admin.Client.PutAsync($"/api/v1/users/{adminId}", removeOwnAdminRole))
        {
            await ApiAssertions.AssertProblemAsync(removeRole, HttpStatusCode.Conflict, "LAST_ADMIN_PROTECTED");
        }

        using (var stillAdmin = await admin.Client.GetAsync("/api/v1/auth/me"))
        {
            Assert.Equal(HttpStatusCode.OK, stillAdmin.StatusCode);
            var me = await stillAdmin.ReadJsonAsync();
            Assert.Contains(AppRoles.Administrator, me.GetProperty("roles").EnumerateArray().Select(role => role.GetString()!));
        }

        using (var profileOnlyUpdate = await admin.Client.PutAsync(
                   $"/api/v1/users/{adminId}",
                   new
                   {
                       fullName = "Ada A. Administrator",
                       employeeCode = "ADM-0001",
                       departmentId = engId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                       roleIds = new[] { adminRoleId },
                   }))
        {
            Assert.Equal(HttpStatusCode.OK, profileOnlyUpdate.StatusCode);
            var payload = await profileOnlyUpdate.ReadJsonAsync();
            Assert.Equal("Ada A. Administrator", payload.GetProperty("fullName").GetString());
            Assert.Contains(
                AppRoles.Administrator,
                payload.GetProperty("roles").EnumerateArray().Select(role => role.GetProperty("name").GetString()!));
        }

        var secondAdmin = await ProvisionAndLoginAsync(
            admin.Client,
            "second.admin@servicedesk.test",
            "Second Administrator",
            "ADM-0002",
            Password,
            AppRoles.Administrator);
        var secondAdminId = secondAdmin.Payload.GetProperty("user").GetProperty("id").GetString()!;

        using (var deactivateFirst = await secondAdmin.Client.PatchAsync(
                   $"/api/v1/users/{adminId}/status",
                   new { isActive = false }))
        {
            Assert.Equal(HttpStatusCode.OK, deactivateFirst.StatusCode);
        }

        using (var firstTokenNowRejected = await admin.Client.GetAsync("/api/v1/auth/me"))
        {
            await ApiAssertions.AssertProblemAsync(firstTokenNowRejected, HttpStatusCode.Unauthorized, "AUTH_UNAUTHENTICATED");
        }

        using (var deactivateLast = await secondAdmin.Client.PatchAsync(
                   $"/api/v1/users/{secondAdminId}/status",
                   new { isActive = false }))
        {
            await ApiAssertions.AssertProblemAsync(deactivateLast, HttpStatusCode.Conflict, "LAST_ADMIN_PROTECTED");
        }

        using (var removeLastRole = await secondAdmin.Client.PutAsync(
                   $"/api/v1/users/{secondAdminId}",
                   new
                   {
                       fullName = "Second Administrator",
                       employeeCode = "ADM-0002",
                       departmentId = engId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                       roleIds = new[] { employeeRoleId },
                   }))
        {
            await ApiAssertions.AssertProblemAsync(removeLastRole, HttpStatusCode.Conflict, "LAST_ADMIN_PROTECTED");
        }

        using (var reactivateFirst = await secondAdmin.Client.PatchAsync(
                   $"/api/v1/users/{adminId}/status",
                   new { isActive = true }))
        {
            Assert.Equal(HttpStatusCode.OK, reactivateFirst.StatusCode);
        }

        using (var removeRoleWhenAnotherAdminExists = await secondAdmin.Client.PutAsync(
                   $"/api/v1/users/{adminId}",
                   new
                   {
                       fullName = "Ada A. Administrator",
                       employeeCode = "ADM-0001",
                       departmentId = engId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                       roleIds = new[] { employeeRoleId },
                   }))
        {
            Assert.Equal(HttpStatusCode.OK, removeRoleWhenAnotherAdminExists.StatusCode);
            var payload = await removeRoleWhenAnotherAdminExists.ReadJsonAsync();
            Assert.Equal(
                [AppRoles.Employee],
                payload.GetProperty("roles").EnumerateArray().Select(role => role.GetProperty("name").GetString()!).ToArray());
        }
    }

    [Fact]
    public async Task Elevated_permissions_are_explicit_protected_and_reflected_by_current_database_state()
    {
        var admin = await LoginAsAdminAsync();
        var adminUser = admin.Payload.GetProperty("user");
        Assert.Equal(
            [AppRoles.Administrator],
            adminUser.GetProperty("roles").EnumerateArray().Select(role => role.GetString()!).ToArray());
        foreach (var collectionName in new[] { "permissions", "teams", "managedTeams" })
        {
            Assert.Empty(adminUser.GetProperty(collectionName).EnumerateArray());
        }

        var permissions = await GetPermissionsAsync(admin.Client);
        Assert.Equal(
            AppPermissions.Catalog.Select(permission => permission.Code).OrderBy(code => code, StringComparer.Ordinal),
            permissions.Select(permission => permission.Code).OrderBy(code => code, StringComparer.Ordinal));
        Assert.All(permissions, permission => Assert.True(long.TryParse(permission.Id, out _)));

        var roles = await GetRolesAsync(admin.Client);
        Assert.Equal(AppRoles.All.OrderBy(role => role, StringComparer.Ordinal), roles.Select(role => role.Name).OrderBy(role => role, StringComparer.Ordinal));
        Assert.All(roles, role => Assert.Empty(role.Permissions));

        var employeeRoleId = roles.Single(role => role.Name == AppRoles.Employee).Id;
        var supportRoleId = roles.Single(role => role.Name == AppRoles.SupportAgent).Id;
        var supportReadId = permissions.Single(permission => permission.Code == AppPermissions.SupportReadAll).Id;
        var supportManageId = permissions.Single(permission => permission.Code == AppPermissions.SupportManageAll).Id;
        var reportReadId = permissions.Single(permission => permission.Code == AppPermissions.ReportReadAll).Id;

        using (var forbiddenGrant = await admin.Client.PutAsync(
                   $"/api/v1/roles/{employeeRoleId}/permissions",
                   new { permissionIds = new[] { supportReadId } }))
        {
            await ApiAssertions.AssertProblemAsync(forbiddenGrant, HttpStatusCode.Conflict, "ROLE_PERMISSION_PROTECTED");
        }

        using (var emptyEmployeeGrant = await admin.Client.PutAsync(
                   $"/api/v1/roles/{employeeRoleId}/permissions",
                   new { permissionIds = Array.Empty<string>() }))
        {
            Assert.Equal(HttpStatusCode.OK, emptyEmployeeGrant.StatusCode);
            var payload = await emptyEmployeeGrant.ReadJsonAsync();
            Assert.Empty(payload.GetProperty("permissions").EnumerateArray());
        }

        var supportAgent = await ProvisionAndLoginAsync(
            admin.Client,
            "support.agent@servicedesk.test",
            "Sam Support",
            "EMP-6001",
            Password,
            AppRoles.SupportAgent);

        using (var beforeGrant = await supportAgent.Client.GetAsync("/api/v1/auth/me"))
        {
            Assert.Equal(HttpStatusCode.OK, beforeGrant.StatusCode);
            var me = await beforeGrant.ReadJsonAsync();
            Assert.Empty(me.GetProperty("permissions").EnumerateArray());
        }

        using (var grant = await admin.Client.PutAsync(
                   $"/api/v1/roles/{supportRoleId}/permissions",
                   new { permissionIds = new[] { supportReadId, reportReadId } }))
        {
            Assert.Equal(HttpStatusCode.OK, grant.StatusCode);
            var payload = await grant.ReadJsonAsync();
            var codes = payload.GetProperty("permissions").EnumerateArray()
                .Select(permission => permission.GetProperty("code").GetString()!)
                .ToArray();
            Assert.Equal([AppPermissions.ReportReadAll, AppPermissions.SupportReadAll], codes);
        }

        // The existing token has no permission claims yet; /auth/me reads current grants from SQL.
        using (var afterGrant = await supportAgent.Client.GetAsync("/api/v1/auth/me"))
        {
            Assert.Equal(HttpStatusCode.OK, afterGrant.StatusCode);
            var me = await afterGrant.ReadJsonAsync();
            var codes = me.GetProperty("permissions").EnumerateArray().Select(item => item.GetString()!).ToArray();
            Assert.Equal([AppPermissions.ReportReadAll, AppPermissions.SupportReadAll], codes);
        }

        var supportUserId = Guid.Parse(supportAgent.Payload.GetProperty("user").GetProperty("id").GetString()!);
        await AssertPermissionHandlerAsync(supportUserId, AppPermissions.SupportReadAll, expected: true);
        await AssertPermissionHandlerAsync(supportUserId, AppPermissions.AuditRead, expected: false);

        using (var replace = await admin.Client.PutAsync(
                   $"/api/v1/roles/{supportRoleId}/permissions",
                   new { permissionIds = new[] { supportManageId } }))
        {
            Assert.Equal(HttpStatusCode.OK, replace.StatusCode);
        }

        using (var afterReplace = await supportAgent.Client.GetAsync("/api/v1/auth/me"))
        {
            var me = await afterReplace.ReadJsonAsync();
            Assert.Equal(
                [AppPermissions.SupportManageAll],
                me.GetProperty("permissions").EnumerateArray().Select(item => item.GetString()!).ToArray());
        }

        await AssertPermissionHandlerAsync(supportUserId, AppPermissions.SupportReadAll, expected: false);
        await AssertPermissionHandlerAsync(supportUserId, AppPermissions.SupportManageAll, expected: true);

        using (var removeAll = await admin.Client.PutAsync(
                   $"/api/v1/roles/{supportRoleId}/permissions",
                   new { permissionIds = Array.Empty<string>() }))
        {
            Assert.Equal(HttpStatusCode.OK, removeAll.StatusCode);
        }

        await AssertPermissionHandlerAsync(supportUserId, AppPermissions.SupportManageAll, expected: false);

        var roleAudit = await WithDbContextAsync(dbContext =>
            dbContext.AuditLogs
                .AsNoTracking()
                .Where(log => log.EntityType == "Role" && log.Action == "RolePermissionsUpdated")
                .OrderBy(log => log.AuditId)
                .ToListAsync());
        Assert.True(roleAudit.Count >= 4);
        Assert.All(roleAudit, log => Assert.Equal(AuditLog.ActorKindUser, log.ActorKind));
        Assert.DoesNotContain(
            roleAudit,
            log => (log.SafeMetadataJson ?? string.Empty).Contains("password", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Authorization_handler_ignores_forged_token_claims_and_reads_current_database_roles()
    {
        var admin = await LoginAsAdminAsync();
        var adminId = admin.Payload.GetProperty("user").GetProperty("id").GetString()!;
        var roles = await GetRolesAsync(admin.Client);
        var adminRoleId = roles.Single(role => role.Name == AppRoles.Administrator).Id;
        var employeeRoleId = roles.Single(role => role.Name == AppRoles.Employee).Id;
        var engId = await GetDepartmentIdAsync("ENG");

        var employee = await ProvisionUserAsync(
            admin.Client,
            "claims.case@servicedesk.test",
            "Cato Claims",
            "EMP-7001",
            Password,
            AppRoles.Employee);
        var employeeId = Guid.Parse(employee.UserId);

        var forgedPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("sub", employee.UserId),
                new Claim("role", AppRoles.Administrator),
                new Claim("permission", AppPermissions.AuditRead),
            ],
            authenticationType: "Test"));

        await AssertHandlerRequirementAsync(
            employeeId,
            forgedPrincipal,
            new RoleRequirement(AppRoles.Administrator),
            expected: false);
        await AssertHandlerRequirementAsync(
            employeeId,
            forgedPrincipal,
            new PermissionRequirement(AppPermissions.AuditRead),
            expected: false);

        using (var promote = await admin.Client.PutAsync(
                   $"/api/v1/users/{employee.UserId}",
                   new
                   {
                       fullName = "Cato Claims",
                       employeeCode = "EMP-7001",
                       departmentId = engId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                       roleIds = new[] { employeeRoleId, adminRoleId },
                   }))
        {
            Assert.Equal(HttpStatusCode.OK, promote.StatusCode);
        }

        // No role claim in the principal at all, yet the database now grants Administrator.
        var claimlessPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", employee.UserId)],
            authenticationType: "Test"));
        await AssertHandlerRequirementAsync(
            employeeId,
            claimlessPrincipal,
            new RoleRequirement(AppRoles.Administrator),
            expected: true);
        await AssertHandlerRequirementAsync(
            employeeId,
            claimlessPrincipal,
            new PermissionRequirement(AppPermissions.AuditRead),
            expected: false);

        var forgedAdminPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("sub", adminId),
                new Claim("permission", AppPermissions.AuditRead),
            ],
            authenticationType: "Test"));
        await AssertHandlerRequirementAsync(
            Guid.Parse(adminId),
            forgedAdminPrincipal,
            new PermissionRequirement(AppPermissions.AuditRead),
            expected: false);
        await AssertHandlerRequirementAsync(
            Guid.Parse(adminId),
            forgedAdminPrincipal,
            new RoleRequirement(AppRoles.Administrator),
            expected: true);
    }

    private async Task AssertPermissionHandlerAsync(Guid userId, string permission, bool expected)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", userId.ToString())],
            authenticationType: "Test"));
        await AssertHandlerRequirementAsync(userId, principal, new PermissionRequirement(permission), expected);
    }

    private async Task AssertHandlerRequirementAsync(
        Guid userId,
        ClaimsPrincipal principal,
        IAuthorizationRequirement requirement,
        bool expected)
    {
        _ = userId;
        await using var scope = Factory.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider
            .GetServices<IAuthorizationHandler>()
            .OfType<CurrentUserAuthorizationHandler>()
            .Single();
        var httpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        httpContext.Items["ServiceDesk.UserAccessSnapshot"] = null;
        var context = new AuthorizationHandlerContext([requirement], principal, httpContext);

        await handler.HandleAsync(context);

        Assert.Equal(expected, context.HasSucceeded);
    }

    private static async Task<IReadOnlyList<PermissionDto>> GetPermissionsAsync(TestApiClient adminClient)
    {
        using var response = await adminClient.GetAsync("/api/v1/permissions");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<List<PermissionDto>>()
            ?? throw new InvalidOperationException("Permissions response was empty.");
    }
}
