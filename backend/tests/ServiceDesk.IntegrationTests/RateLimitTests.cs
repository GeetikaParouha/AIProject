using System.Net;
using ServiceDesk.IntegrationTests.Support;

namespace ServiceDesk.IntegrationTests;

public sealed class RateLimitTests(RateLimitApiFixture fixture)
    : SqlApiTestBase(fixture), IClassFixture<RateLimitApiFixture>
{

    [Fact]
    public async Task Auth_endpoints_return_429_problem_details_after_the_configured_limit()
    {
        var client = new TestApiClient(Factory);

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var rejected = await client.PostAsync(
                "/api/v1/auth/login",
                new { email = "rate.limit@servicedesk.test", password = "Wrong!Passw0rd-2026" });
            await ApiAssertions.AssertProblemAsync(
                rejected,
                HttpStatusCode.Unauthorized,
                "AUTH_INVALID_CREDENTIALS");
        }

        using var limited = await client.PostAsync(
            "/api/v1/auth/login",
            new { email = ServiceDeskTestFactory.AdminEmail, password = ServiceDeskTestFactory.AdminPassword });
        await ApiAssertions.AssertProblemAsync(limited, HttpStatusCode.TooManyRequests, "RATE_LIMIT_EXCEEDED");
        Assert.True(limited.Headers.Contains("Retry-After"));

        using var me = await client.GetAsync("/api/v1/auth/me");
        await ApiAssertions.AssertProblemAsync(me, HttpStatusCode.Unauthorized, "AUTH_UNAUTHENTICATED");
    }
}
