using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ServiceDesk.IntegrationTests.Support;

/// <summary>
/// Small typed wrapper around HttpClient that keeps the access token in memory, tracks the
/// readable CSRF cookie and lets tests add Origin/CSRF headers (or deliberately omit them).
/// </summary>
public sealed class TestApiClient : IDisposable
{
    private readonly HttpClient _http;

    public TestApiClient(WebApplicationFactory<Program> factory, bool handleCookies = true)
    {
        _http = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = handleCookies,
            AllowAutoRedirect = false,
        });
    }

    public string? AccessToken { get; set; }

    public string? RefreshCookie { get; private set; }

    public string? CsrfToken { get; private set; }

    public void Dispose() => _http.Dispose();

    public void SetSession(string? refreshCookie, string? csrfToken)
    {
        RefreshCookie = refreshCookie;
        CsrfToken = csrfToken;
    }

    public Task<HttpResponseMessage> GetAsync(string path) =>
        SendAsync(HttpMethod.Get, path);

    public Task<HttpResponseMessage> PostAsync(
        string path,
        object? body = null,
        bool useBearer = true,
        string? origin = null,
        bool attachCsrf = false,
        string? csrfToken = null,
        string? cookieHeader = null) =>
        SendAsync(HttpMethod.Post, path, body, useBearer, origin, attachCsrf, csrfToken, cookieHeader);

    public Task<HttpResponseMessage> PutAsync(
        string path,
        object? body = null,
        bool useBearer = true) =>
        SendAsync(HttpMethod.Put, path, body, useBearer);

    public Task<HttpResponseMessage> PatchAsync(string path, object? body = null) =>
        SendAsync(HttpMethod.Patch, path, body, useBearer: true);

    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        object? body = null,
        bool useBearer = true,
        string? origin = null,
        bool attachCsrf = false,
        string? csrfToken = null,
        string? cookieHeader = null)
    {
        using var request = new HttpRequestMessage(method, path);

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (useBearer && !string.IsNullOrEmpty(AccessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
        }

        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        if (attachCsrf)
        {
            var effectiveCsrfToken = csrfToken ?? CsrfToken;
            if (effectiveCsrfToken is not null)
            {
                request.Headers.TryAddWithoutValidation("X-CSRF-Token", effectiveCsrfToken);
            }
        }

        if (cookieHeader is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
        }

        var response = await _http.SendAsync(request);
        UpdateSessionState(response);
        return response;
    }

    public void ApplyLoginResponse(JsonElement payload)
    {
        AccessToken = payload.GetProperty("accessToken").GetString();
    }

    private void UpdateSessionState(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var setCookieValues))
        {
            return;
        }

        foreach (var setCookie in setCookieValues)
        {
            var firstSegment = setCookie.Split(';', 2, StringSplitOptions.TrimEntries)[0];
            var separator = firstSegment.IndexOf('=', StringComparison.Ordinal);

            if (separator <= 0)
            {
                continue;
            }

            var name = firstSegment[..separator];
            var value = firstSegment[(separator + 1)..];

            if (name == AuthCookieNames.Refresh)
            {
                RefreshCookie = string.IsNullOrEmpty(value) ? null : value;
            }
            else if (name == AuthCookieNames.Csrf)
            {
                CsrfToken = string.IsNullOrEmpty(value) ? null : value;
            }
        }
    }
}

public static class AuthCookieNames
{
    public const string Refresh = "sd_refresh";
    public const string Csrf = "sd_csrf";
}

public static class JsonTestExtensions
{
    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
