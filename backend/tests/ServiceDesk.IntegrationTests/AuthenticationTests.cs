using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServiceDesk.Domain.Audit;
using ServiceDesk.Domain.Identity;
using ServiceDesk.IntegrationTests.Support;

namespace ServiceDesk.IntegrationTests;

public sealed class AuthenticationTests(AuthenticationApiFixture fixture)
    : SqlApiTestBase(fixture), IClassFixture<AuthenticationApiFixture>
{
    private const string EmployeePassword = "Employee!Passw0rd-2026";
    private const string ChangedPassword = "Changed!Passw0rd-2026";

    [Fact]
    public async Task Admin_provisioning_password_setup_login_and_logout_round_trip_works()
    {
        var admin = await LoginAsAdminAsync();
        var employee = await ProvisionUserAsync(
            admin.Client,
            "employee.one@servicedesk.test",
            "Emma Employee",
            "EMP-0001",
            EmployeePassword,
            "Employee");

        Assert.NotEmpty(employee.InvitationToken);

        var client = new TestApiClient(Factory);
        using var loginResponse = await client.PostAsync(
            "/api/v1/auth/login",
            new { email = employee.Email, password = employee.Password });

        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var payload = await loginResponse.ReadJsonAsync();
        client.ApplyLoginResponse(payload);

        Assert.False(string.IsNullOrWhiteSpace(client.AccessToken));
        Assert.Equal(600, payload.GetProperty("expiresIn").GetInt32());

        var user = payload.GetProperty("user");
        Assert.Equal(employee.UserId, user.GetProperty("id").GetString());
        Assert.Equal(employee.EmployeeId, user.GetProperty("employeeId").GetString());
        Assert.Equal(employee.Email, user.GetProperty("email").GetString());
        Assert.Equal("Emma Employee", user.GetProperty("fullName").GetString());
        Assert.Equal(["Employee"], user.GetProperty("roles").EnumerateArray().Select(item => item.GetString()!).ToArray());
        Assert.Empty(user.GetProperty("permissions").EnumerateArray());
        Assert.Empty(user.GetProperty("teams").EnumerateArray());
        Assert.Empty(user.GetProperty("managedTeams").EnumerateArray());

        var setCookies = ApiAssertions.GetSetCookieHeaders(loginResponse);
        var refreshHeader = Assert.Single(setCookies, header => header.StartsWith("sd_refresh=", StringComparison.Ordinal));
        var csrfHeader = Assert.Single(setCookies, header => header.StartsWith("sd_csrf=", StringComparison.Ordinal));

        Assert.Contains("httponly", refreshHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", refreshHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", refreshHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/v1/auth", refreshHeader, StringComparison.OrdinalIgnoreCase);

        Assert.DoesNotContain("httponly", csrfHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", csrfHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", csrfHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/;", csrfHeader + ";", StringComparison.OrdinalIgnoreCase);

        Assert.False(string.IsNullOrWhiteSpace(client.RefreshCookie));
        Assert.False(string.IsNullOrWhiteSpace(client.CsrfToken));

        using var meResponse = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var me = await meResponse.ReadJsonAsync();
        Assert.Equal(employee.UserId, me.GetProperty("id").GetString());
        Assert.Equal("Employee", me.GetProperty("roles")[0].GetString());
        Assert.DoesNotContain("password", me.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("refreshToken", me.GetRawText(), StringComparison.OrdinalIgnoreCase);

        using var anonymous = new TestApiClient(Factory);
        using var unauthenticated = await anonymous.GetAsync("/api/v1/auth/me");
        await ApiAssertions.AssertProblemAsync(unauthenticated, HttpStatusCode.Unauthorized, "AUTH_UNAUTHENTICATED");

        var savedRefresh = client.RefreshCookie!;
        var savedCsrf = client.CsrfToken!;

        using var logoutResponse = await client.PostAsync(
            "/api/v1/auth/logout",
            origin: ServiceDeskTestFactory.AllowedOrigin,
            attachCsrf: true);
        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);
        Assert.Null(client.RefreshCookie);
        Assert.Null(client.CsrfToken);

        var rawClient = new TestApiClient(Factory, handleCookies: false);
        using var refreshAfterLogout = await rawClient.PostAsync(
            "/api/v1/auth/refresh",
            origin: ServiceDeskTestFactory.AllowedOrigin,
            attachCsrf: true,
            csrfToken: savedCsrf,
            cookieHeader: CookieHeader(savedRefresh, savedCsrf));
        await ApiAssertions.AssertProblemAsync(
            refreshAfterLogout,
            HttpStatusCode.Unauthorized,
            "AUTH_INVALID_REFRESH_TOKEN");
    }

    [Fact]
    public async Task Unknown_email_wrong_password_and_locked_account_return_identical_generic_error()
    {
        var admin = await LoginAsAdminAsync();
        var employee = await ProvisionUserAsync(
            admin.Client,
            "lockout.case@servicedesk.test",
            "Liam Lockout",
            "EMP-0002",
            EmployeePassword,
            "Employee");

        var anonymous = new TestApiClient(Factory);

        using var unknownResponse = await anonymous.PostAsync(
            "/api/v1/auth/login",
            new { email = "nobody@servicedesk.test", password = EmployeePassword });
        var unknownProblem = await ApiAssertions.AssertProblemAsync(
            unknownResponse,
            HttpStatusCode.Unauthorized,
            "AUTH_INVALID_CREDENTIALS");

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var wrongResponse = await anonymous.PostAsync(
                "/api/v1/auth/login",
                new { email = employee.Email, password = "Wrong!Passw0rd-2026" });
            var wrongProblem = await ApiAssertions.AssertProblemAsync(
                wrongResponse,
                HttpStatusCode.Unauthorized,
                "AUTH_INVALID_CREDENTIALS");
            AssertSameGenericError(unknownProblem, wrongProblem);
        }

        using var lockedResponse = await anonymous.PostAsync(
            "/api/v1/auth/login",
            new { email = employee.Email, password = employee.Password });
        var lockedProblem = await ApiAssertions.AssertProblemAsync(
            lockedResponse,
            HttpStatusCode.Unauthorized,
            "AUTH_INVALID_CREDENTIALS");
        AssertSameGenericError(unknownProblem, lockedProblem);

        var lockoutState = await WithDbContextAsync(async dbContext =>
        {
            var user = await dbContext.Users.SingleAsync(candidate => candidate.Id == Guid.Parse(employee.UserId));
            return (user.AccessFailedCount, user.LockoutEnd);
        });

        // Identity sets the lockout window after the configured number of failures; the correct
        // password was still rejected with the same generic error while the window is active.
        Assert.NotNull(lockoutState.LockoutEnd);
        Assert.True(lockoutState.LockoutEnd > DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Forgot_password_is_generic_and_reset_token_is_single_use_and_unlocks_account()
    {
        var admin = await LoginAsAdminAsync();
        var employee = await ProvisionUserAsync(
            admin.Client,
            "reset.case@servicedesk.test",
            "Rita Reset",
            "EMP-0003",
            EmployeePassword,
            "Employee");

        var anonymous = new TestApiClient(Factory);

        // Lock the account first so the reset path also proves lockout is cleared.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var wrong = await anonymous.PostAsync(
                "/api/v1/auth/login",
                new { email = employee.Email, password = "Wrong!Passw0rd-2026" });
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        using var unknownForgot = await anonymous.PostAsync(
            "/api/v1/auth/forgot-password",
            new { email = "missing.account@servicedesk.test" });
        Assert.Equal(HttpStatusCode.Accepted, unknownForgot.StatusCode);
        var unknownBody = await unknownForgot.ReadJsonAsync();

        using var knownForgot = await anonymous.PostAsync(
            "/api/v1/auth/forgot-password",
            new { email = employee.Email });
        Assert.Equal(HttpStatusCode.Accepted, knownForgot.StatusCode);
        var knownBody = await knownForgot.ReadJsonAsync();

        Assert.Equal(
            unknownBody.GetProperty("message").GetString(),
            knownBody.GetProperty("message").GetString());
        Assert.Null(Factory.EmailSender.LatestPasswordResetFor("missing.account@servicedesk.test"));
        var resetNotification = Factory.EmailSender.LatestPasswordResetFor(employee.Email);
        Assert.NotNull(resetNotification);
        Assert.Equal(employee.UserId, resetNotification.UserId.ToString());
        Assert.False(string.IsNullOrWhiteSpace(resetNotification.Token));

        const string newPassword = "Reset!Passw0rd-2026";

        using var badToken = await anonymous.PostAsync(
            "/api/v1/auth/reset-password",
            new { userId = employee.UserId, token = resetNotification.Token + "x", newPassword });
        await ApiAssertions.AssertProblemAsync(badToken, HttpStatusCode.BadRequest, "AUTH_INVALID_RESET_TOKEN");

        using var weakPassword = await anonymous.PostAsync(
            "/api/v1/auth/reset-password",
            new { userId = employee.UserId, token = resetNotification.Token, newPassword = "short" });
        var weakProblem = await ApiAssertions.AssertProblemAsync(
            weakPassword,
            HttpStatusCode.BadRequest,
            "VALIDATION_FAILED");
        Assert.True(weakProblem.GetProperty("errors").TryGetProperty("newPassword", out var passwordErrors));
        Assert.NotEmpty(passwordErrors.EnumerateArray());

        using var resetResponse = await anonymous.PostAsync(
            "/api/v1/auth/reset-password",
            new { userId = employee.UserId, token = resetNotification.Token, newPassword });
        Assert.Equal(HttpStatusCode.NoContent, resetResponse.StatusCode);

        using var reusedToken = await anonymous.PostAsync(
            "/api/v1/auth/reset-password",
            new { userId = employee.UserId, token = resetNotification.Token, newPassword = "Another!Passw0rd-2026" });
        await ApiAssertions.AssertProblemAsync(reusedToken, HttpStatusCode.BadRequest, "AUTH_INVALID_RESET_TOKEN");

        using var oldPasswordLogin = await anonymous.PostAsync(
            "/api/v1/auth/login",
            new { email = employee.Email, password = employee.Password });
        await ApiAssertions.AssertProblemAsync(oldPasswordLogin, HttpStatusCode.Unauthorized, "AUTH_INVALID_CREDENTIALS");

        using var newPasswordLogin = await anonymous.PostAsync(
            "/api/v1/auth/login",
            new { email = employee.Email, password = newPassword });
        Assert.Equal(HttpStatusCode.OK, newPasswordLogin.StatusCode);

        // Provisioning already wrote one PasswordReset audit; the forgot-password reset is the latest.
        var audit = await WithDbContextAsync(async dbContext =>
            await dbContext.AuditLogs
                .AsNoTracking()
                .Where(log => log.EntityId == employee.UserId && log.Action == "PasswordReset")
                .OrderByDescending(log => log.AuditId)
                .FirstAsync());
        Assert.Equal(AuditLog.ActorKindUser, audit.ActorKind);
        Assert.DoesNotContain(resetNotification.Token, audit.SafeMetadataJson ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(newPassword, audit.SafeMetadataJson ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refresh_tokens_rotate_and_replaying_a_rotated_token_revokes_the_family()
    {
        var admin = await LoginAsAdminAsync();
        var employee = await ProvisionUserAsync(
            admin.Client,
            "refresh.case@servicedesk.test",
            "Ravi Refresh",
            "EMP-0004",
            EmployeePassword,
            "Employee");

        var session = await LoginAsync(employee.Email, employee.Password);
        var client = session.Client;
        var firstRefresh = client.RefreshCookie!;
        var firstCsrf = client.CsrfToken!;
        var firstAccess = client.AccessToken!;

        using var refreshResponse = await client.PostAsync(
            "/api/v1/auth/refresh",
            origin: ServiceDeskTestFactory.AllowedOrigin,
            attachCsrf: true);
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);
        var rotatedPayload = await refreshResponse.ReadJsonAsync();
        client.ApplyLoginResponse(rotatedPayload);

        var secondRefresh = client.RefreshCookie!;
        var secondCsrf = client.CsrfToken!;
        Assert.NotEqual(firstRefresh, secondRefresh);
        Assert.NotEqual(firstAccess, client.AccessToken);
        Assert.NotEqual(firstCsrf, secondCsrf);

        using var meResponse = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);

        var rawClient = new TestApiClient(Factory, handleCookies: false);
        using var replayResponse = await rawClient.PostAsync(
            "/api/v1/auth/refresh",
            origin: ServiceDeskTestFactory.AllowedOrigin,
            attachCsrf: true,
            csrfToken: firstCsrf,
            cookieHeader: CookieHeader(firstRefresh, firstCsrf));
        await ApiAssertions.AssertProblemAsync(
            replayResponse,
            HttpStatusCode.Unauthorized,
            "AUTH_INVALID_REFRESH_TOKEN");

        // The rotated token belonged to the same family and must now be revoked as well.
        using var familyResponse = await rawClient.PostAsync(
            "/api/v1/auth/refresh",
            origin: ServiceDeskTestFactory.AllowedOrigin,
            attachCsrf: true,
            csrfToken: secondCsrf,
            cookieHeader: CookieHeader(secondRefresh, secondCsrf));
        await ApiAssertions.AssertProblemAsync(
            familyResponse,
            HttpStatusCode.Unauthorized,
            "AUTH_INVALID_REFRESH_TOKEN");

        var tokens = await WithDbContextAsync(async dbContext =>
            await dbContext.RefreshTokens
                .AsNoTracking()
                .Where(token => token.UserId == Guid.Parse(employee.UserId))
                .OrderBy(token => token.CreatedAtUtc)
                .ToListAsync());

        Assert.Equal(2, tokens.Count);
        Assert.All(tokens, token => Assert.NotNull(token.RevokedAtUtc));
        Assert.All(tokens, token => Assert.Equal(32, token.TokenHash.Length));
        Assert.Equal(tokens[0].FamilyId, tokens[1].FamilyId);
        Assert.Equal(tokens[1].TokenId, tokens[0].ReplacedByTokenId);

        // Both replay attempts of a revoked family token are recorded as system security events.
        var reuseAudits = await WithDbContextAsync(async dbContext =>
            await dbContext.AuditLogs
                .AsNoTracking()
                .Where(log =>
                    log.EntityId == employee.UserId && log.Action == "RefreshTokenReuseDetected")
                .ToListAsync());
        Assert.NotEmpty(reuseAudits);
        Assert.All(reuseAudits, audit => Assert.Equal(AuditLog.ActorKindSystem, audit.ActorKind));
        Assert.All(reuseAudits, audit =>
        {
            Assert.DoesNotContain(firstRefresh, audit.SafeMetadataJson ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain(secondRefresh, audit.SafeMetadataJson ?? string.Empty, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Disabling_an_account_blocks_existing_access_token_refresh_and_login()
    {
        var admin = await LoginAsAdminAsync();
        var employee = await ProvisionUserAsync(
            admin.Client,
            "disable.case@servicedesk.test",
            "Dina Disable",
            "EMP-0005",
            EmployeePassword,
            "Employee");
        var session = await LoginAsync(employee.Email, employee.Password);
        var savedRefresh = session.Client.RefreshCookie!;
        var savedCsrf = session.Client.CsrfToken!;

        using var disableResponse = await admin.Client.PatchAsync(
            $"/api/v1/users/{employee.UserId}/status",
            new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, disableResponse.StatusCode);

        using var meResponse = await session.Client.GetAsync("/api/v1/auth/me");
        await ApiAssertions.AssertProblemAsync(meResponse, HttpStatusCode.Unauthorized, "AUTH_UNAUTHENTICATED");

        var rawClient = new TestApiClient(Factory, handleCookies: false);
        using var refreshResponse = await rawClient.PostAsync(
            "/api/v1/auth/refresh",
            origin: ServiceDeskTestFactory.AllowedOrigin,
            attachCsrf: true,
            csrfToken: savedCsrf,
            cookieHeader: CookieHeader(savedRefresh, savedCsrf));
        await ApiAssertions.AssertProblemAsync(
            refreshResponse,
            HttpStatusCode.Unauthorized,
            "AUTH_INVALID_REFRESH_TOKEN");

        using var loginResponse = await rawClient.PostAsync(
            "/api/v1/auth/login",
            new { email = employee.Email, password = employee.Password });
        await ApiAssertions.AssertProblemAsync(loginResponse, HttpStatusCode.Unauthorized, "AUTH_INVALID_CREDENTIALS");

        using var enableResponse = await admin.Client.PatchAsync(
            $"/api/v1/users/{employee.UserId}/status",
            new { isActive = true });
        Assert.Equal(HttpStatusCode.OK, enableResponse.StatusCode);

        var reactivated = await LoginAsync(employee.Email, employee.Password);
        Assert.NotEmpty(reactivated.AccessToken);
    }

    [Fact]
    public async Task Refresh_and_logout_require_an_allowed_origin_and_matching_csrf_token()
    {
        var admin = await LoginAsAdminAsync();
        var employee = await ProvisionUserAsync(
            admin.Client,
            "csrf.case@servicedesk.test",
            "Casey Csrf",
            "EMP-0007",
            EmployeePassword,
            "Employee");
        var session = await LoginAsync(employee.Email, employee.Password);
        var client = session.Client;

        var rejectedAttempts = new (string? Origin, bool AttachCsrf, string? CsrfOverride)[]
        {
            (null, true, null),
            ("https://evil.example", true, null),
            ("http://localhost:4200.evil.example", true, null),
            (ServiceDeskTestFactory.AllowedOrigin, false, null),
            (ServiceDeskTestFactory.AllowedOrigin, true, "not-the-cookie-csrf-token"),
        };

        foreach (var attempt in rejectedAttempts)
        {
            using var rejectedRefresh = await client.PostAsync(
                "/api/v1/auth/refresh",
                origin: attempt.Origin,
                attachCsrf: attempt.AttachCsrf,
                csrfToken: attempt.CsrfOverride);
            await ApiAssertions.AssertProblemAsync(
                rejectedRefresh,
                HttpStatusCode.Forbidden,
                "AUTH_CSRF_VALIDATION_FAILED");
        }

        // Failed CSRF checks must not consume the session; a verified refresh still rotates it.
        using (var validRefresh = await client.PostAsync(
                   "/api/v1/auth/refresh",
                   origin: ServiceDeskTestFactory.AllowedOrigin,
                   attachCsrf: true))
        {
            Assert.Equal(HttpStatusCode.OK, validRefresh.StatusCode);
            client.ApplyLoginResponse(await validRefresh.ReadJsonAsync());
        }

        foreach (var attempt in rejectedAttempts)
        {
            using var rejectedLogout = await client.PostAsync(
                "/api/v1/auth/logout",
                origin: attempt.Origin,
                attachCsrf: attempt.AttachCsrf,
                csrfToken: attempt.CsrfOverride);
            await ApiAssertions.AssertProblemAsync(
                rejectedLogout,
                HttpStatusCode.Forbidden,
                "AUTH_CSRF_VALIDATION_FAILED");
        }

        using (var validLogout = await client.PostAsync(
                   "/api/v1/auth/logout",
                   origin: ServiceDeskTestFactory.AllowedOrigin,
                   attachCsrf: true))
        {
            Assert.Equal(HttpStatusCode.NoContent, validLogout.StatusCode);
        }
    }

    [Fact]
    public async Task Changing_password_requires_current_password_and_invalidates_existing_sessions()
    {
        var admin = await LoginAsAdminAsync();
        var employee = await ProvisionUserAsync(
            admin.Client,
            "change.case@servicedesk.test",
            "Cora Change",
            "EMP-0006",
            EmployeePassword,
            "Employee");

        using (var anonymous = new TestApiClient(Factory))
        using (var unauthenticated = await anonymous.PostAsync(
                   "/api/v1/auth/change-password",
                   new { currentPassword = EmployeePassword, newPassword = ChangedPassword }))
        {
            await ApiAssertions.AssertProblemAsync(
                unauthenticated,
                HttpStatusCode.Unauthorized,
                "AUTH_UNAUTHENTICATED");
        }

        var session = await LoginAsync(employee.Email, employee.Password);
        var client = session.Client;
        var savedRefresh = client.RefreshCookie!;
        var savedCsrf = client.CsrfToken!;

        using var wrongCurrent = await client.PostAsync(
            "/api/v1/auth/change-password",
            new { currentPassword = "Wrong!Passw0rd-2026", newPassword = ChangedPassword });
        await ApiAssertions.AssertProblemAsync(
            wrongCurrent,
            HttpStatusCode.BadRequest,
            "AUTH_INVALID_CURRENT_PASSWORD");

        using var weakNew = await client.PostAsync(
            "/api/v1/auth/change-password",
            new { currentPassword = EmployeePassword, newPassword = "weak" });
        var weakProblem = await ApiAssertions.AssertProblemAsync(
            weakNew,
            HttpStatusCode.BadRequest,
            "VALIDATION_FAILED");
        Assert.True(weakProblem.GetProperty("errors").TryGetProperty("newPassword", out _));

        using var changeResponse = await client.PostAsync(
            "/api/v1/auth/change-password",
            new { currentPassword = EmployeePassword, newPassword = ChangedPassword });
        Assert.Equal(HttpStatusCode.NoContent, changeResponse.StatusCode);
        Assert.Null(client.RefreshCookie);
        Assert.Null(client.CsrfToken);

        using var staleAccess = await client.GetAsync("/api/v1/auth/me");
        await ApiAssertions.AssertProblemAsync(staleAccess, HttpStatusCode.Unauthorized, "AUTH_UNAUTHENTICATED");

        var rawClient = new TestApiClient(Factory, handleCookies: false);
        using var staleRefresh = await rawClient.PostAsync(
            "/api/v1/auth/refresh",
            origin: ServiceDeskTestFactory.AllowedOrigin,
            attachCsrf: true,
            csrfToken: savedCsrf,
            cookieHeader: CookieHeader(savedRefresh, savedCsrf));
        await ApiAssertions.AssertProblemAsync(staleRefresh, HttpStatusCode.Unauthorized, "AUTH_INVALID_REFRESH_TOKEN");

        using var oldPassword = await rawClient.PostAsync(
            "/api/v1/auth/login",
            new { email = employee.Email, password = EmployeePassword });
        await ApiAssertions.AssertProblemAsync(oldPassword, HttpStatusCode.Unauthorized, "AUTH_INVALID_CREDENTIALS");

        var newSession = await LoginAsync(employee.Email, ChangedPassword);
        Assert.NotEmpty(newSession.AccessToken);

        var auditCount = await WithDbContextAsync(dbContext =>
            dbContext.AuditLogs.CountAsync(log => log.EntityId == employee.UserId && log.Action == "PasswordChanged"));
        Assert.Equal(1, auditCount);
    }

    private static string CookieHeader(string refreshToken, string csrfToken) =>
        $"sd_refresh={refreshToken}; sd_csrf={csrfToken}";

    private static void AssertSameGenericError(JsonElement expected, JsonElement actual)
    {
        Assert.Equal(expected.GetProperty("code").GetString(), actual.GetProperty("code").GetString());
        Assert.Equal(expected.GetProperty("title").GetString(), actual.GetProperty("title").GetString());
        Assert.Equal(expected.GetProperty("detail").GetString(), actual.GetProperty("detail").GetString());
        Assert.NotEqual(expected.GetProperty("traceId").GetString(), actual.GetProperty("traceId").GetString());
    }
}
