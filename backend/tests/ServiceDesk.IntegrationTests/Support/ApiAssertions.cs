using System.Net;
using System.Text.Json;

namespace ServiceDesk.IntegrationTests.Support;

public static class ApiAssertions
{
    public static async Task<JsonElement> AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string expectedCode)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            status == response.StatusCode,
            $"Expected HTTP {(int)status} but received {(int)response.StatusCode}. Body: {body}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var document = JsonDocument.Parse(body);
        var payload = document.RootElement.Clone();
        Assert.Equal((int)status, payload.GetProperty("status").GetInt32());
        Assert.Equal(expectedCode, payload.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("detail").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("traceId").GetString()));
        Assert.DoesNotContain("StackTrace", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SqlException", body, StringComparison.OrdinalIgnoreCase);
        return payload;
    }

    public static IReadOnlyList<string> GetSetCookieHeaders(HttpResponseMessage response)
    {
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var values));
        return values.ToArray();
    }
}
