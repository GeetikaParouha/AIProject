using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ServiceDesk.Application.Features.Administration.Roles;
using ServiceDesk.Infrastructure.Persistence;

namespace ServiceDesk.IntegrationTests.Support;

/// <summary>
/// xUnit base for integration classes. Each class fixture owns one SQL Server database and API host;
/// the schema is applied with the real EF migrations and the reference/admin data is seeded through
/// the production initializer, so constraints, Identity stores and authorization run against actual
/// SQL Server. Every test starts from a clean, freshly seeded database.
/// </summary>
public abstract class SqlApiTestBase : IAsyncLifetime
{
    private readonly SqlApiFixture _fixture;

    protected SqlApiTestBase(SqlApiFixture fixture)
    {
        _fixture = fixture;
    }

    protected ServiceDeskTestFactory Factory => _fixture.Factory;

    public Task InitializeAsync() => _fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    protected async Task<long> GetDepartmentIdAsync(string code = "ENG")
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();
        return await dbContext.Departments
            .Where(department => department.Code == code)
            .Select(department => department.DepartmentId)
            .SingleAsync();
    }

    protected async Task<AuthenticatedTestClient> LoginAsync(string email, string password)
    {
        var client = new TestApiClient(Factory);
        using var response = await client.PostAsync(
            "/api/v1/auth/login",
            new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.ReadJsonAsync();
        client.ApplyLoginResponse(payload);
        return new AuthenticatedTestClient(client, payload);
    }

    protected Task<AuthenticatedTestClient> LoginAsAdminAsync() =>
        LoginAsync(ServiceDeskTestFactory.AdminEmail, ServiceDeskTestFactory.AdminPassword);

    protected async Task<IReadOnlyList<RoleDto>> GetRolesAsync(TestApiClient adminClient)
    {
        using var response = await adminClient.GetAsync("/api/v1/roles");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<List<RoleDto>>()
            ?? throw new InvalidOperationException("Roles response was empty.");
    }

    protected async Task<ProvisionedUser> ProvisionUserAsync(
        TestApiClient adminClient,
        string email,
        string fullName,
        string employeeCode,
        string password,
        params string[] roleNames)
    {
        var departmentId = await GetDepartmentIdAsync();
        var roles = await GetRolesAsync(adminClient);
        var roleIds = roleNames
            .Select(name => roles.Single(role => role.Name == name).Id)
            .ToArray();

        using var createResponse = await adminClient.PostAsync(
            "/api/v1/users",
            new
            {
                email,
                fullName,
                employeeCode,
                departmentId = departmentId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                roleIds,
            });

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.ReadJsonAsync();
        var userId = created.GetProperty("id").GetString()!;
        var employeeId = created.GetProperty("employeeId").GetString()!;

        var invitation = Factory.EmailSender.LatestInvitationFor(email);
        Assert.Equal(userId, invitation.UserId.ToString());

        using var resetClient = new TestApiClient(Factory);
        using var resetResponse = await resetClient.PostAsync(
            "/api/v1/auth/reset-password",
            new
            {
                userId,
                token = invitation.Token,
                newPassword = password,
            });
        Assert.Equal(HttpStatusCode.NoContent, resetResponse.StatusCode);

        return new ProvisionedUser(userId, employeeId, email, password, employeeCode, invitation.Token);
    }

    protected async Task<AuthenticatedTestClient> ProvisionAndLoginAsync(
        TestApiClient adminClient,
        string email,
        string fullName,
        string employeeCode,
        string password,
        params string[] roleNames)
    {
        var user = await ProvisionUserAsync(adminClient, email, fullName, employeeCode, password, roleNames);
        var session = await LoginAsync(user.Email, user.Password);
        Assert.Equal(user.UserId, session.Payload.GetProperty("user").GetProperty("id").GetString());
        return session;
    }

    protected async Task<T> WithDbContextAsync<T>(Func<ServiceDeskDbContext, Task<T>> action)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();
        return await action(dbContext);
    }

    protected async Task WithDbContextAsync(Func<ServiceDeskDbContext, Task> action)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ServiceDeskDbContext>();
        await action(dbContext);
    }
}

public sealed record AuthenticatedTestClient(TestApiClient Client, JsonElement Payload)
{
    public string AccessToken => Payload.GetProperty("accessToken").GetString()!;

    public string? UserId => Payload.GetProperty("user").GetProperty("id").GetString();
}

public sealed record ProvisionedUser(
    string UserId,
    string EmployeeId,
    string Email,
    string Password,
    string EmployeeCode,
    string InvitationToken);
