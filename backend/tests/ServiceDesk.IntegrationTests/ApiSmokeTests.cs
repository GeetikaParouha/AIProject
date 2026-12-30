using System.Net;
using System.Text.Json;
using ServiceDesk.IntegrationTests.Support;

namespace ServiceDesk.IntegrationTests;

public sealed class ApiSmokeTests
{
    [Fact]
    public async Task Liveness_endpoint_reports_healthy_without_database_access()
    {
        using var factory = new ServiceDeskTestFactory(configure: settings =>
        {
            settings["ConnectionStrings:ServiceDesk"] =
                "Server=127.0.0.1,1;Database=ServiceDesk_Unavailable;User Id=sa;Password=not-a-real-password;TrustServerCertificate=True;Encrypt=False;Connect Timeout=1";
        });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", (await response.Content.ReadAsStringAsync()).Trim());
    }

    [Fact]
    public async Task Unknown_endpoint_returns_problem_details_with_trace_id_and_code()
    {
        using var factory = new ServiceDeskTestFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/not-a-real-route");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var payload = JsonDocument.Parse(body);
        Assert.Equal(404, payload.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("NOT_FOUND", payload.RootElement.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(payload.RootElement.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task OpenApi_document_is_served_in_development_with_identity_routes()
    {
        using var factory = new ServiceDeskTestFactory(environment: "Development");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        using var document = JsonDocument.Parse(body);
        Assert.True(document.RootElement.TryGetProperty("openapi", out _));
        var paths = document.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/v1/auth/login", out _));
        Assert.True(paths.TryGetProperty("/api/v1/users", out _));
        Assert.True(paths.TryGetProperty("/api/v1/roles", out _));
    }

    [Fact]
    public async Task Readiness_reports_unavailable_when_sql_cannot_be_reached_while_liveness_stays_healthy()
    {
        using var factory = new ServiceDeskTestFactory(configure: settings =>
        {
            settings["ConnectionStrings:ServiceDesk"] =
                "Server=127.0.0.1,1;Database=ServiceDesk_Unavailable;User Id=sa;Password=not-a-real-password;TrustServerCertificate=True;Encrypt=False;Connect Timeout=1";
        });
        using var client = factory.CreateClient();

        using var readiness = await client.GetAsync("/health/ready");
        using var liveness = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, readiness.StatusCode);
        Assert.DoesNotContain("not-a-real-password", await readiness.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
    }
}
