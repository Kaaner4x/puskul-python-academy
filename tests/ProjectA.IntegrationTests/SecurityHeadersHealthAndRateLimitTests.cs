using System.Net;
using ProjectA.IntegrationTests.Infrastructure;
using Xunit;

namespace ProjectA.IntegrationTests;

public sealed class SecurityHeadersHealthAndRateLimitTests
{
    [Fact]
    public async Task SecurityHeaders_AreAppliedToHttpResponses()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient();

        using var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("SAMEORIGIN", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("strict-origin-when-cross-origin", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("same-origin", response.Headers.GetValues("Cross-Origin-Opener-Policy").Single());
        Assert.Equal("same-origin", response.Headers.GetValues("Cross-Origin-Resource-Policy").Single());

        string csp = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("script-src 'self' 'wasm-unsafe-eval'", csp);
        Assert.DoesNotContain("script-src 'self' 'unsafe-inline'", csp);
        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task HealthChecks_LiveAndReady_Return200Healthy()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient();

        using var live = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal("Healthy", await live.Content.ReadAsStringAsync());

        using var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("Healthy", await ready.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task StaticAssets_WasmAndData_ServeExpectedMimeTypes()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient();

        using var wasm = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/love/love.wasm"));
        Assert.Equal(HttpStatusCode.OK, wasm.StatusCode);
        Assert.Equal("application/wasm", wasm.Content.Headers.ContentType?.MediaType);

        using var data = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/love/game.data"));
        Assert.Equal(HttpStatusCode.OK, data.StatusCode);
        Assert.Equal("application/octet-stream", data.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task RateLimiter_AuthPolicy_Returns429WhenLimitExceeded()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        // Auth policy permits 10 requests per minute per IP; 11th must return 429.
        HttpStatusCode lastStatus = HttpStatusCode.OK;
        for (int i = 0; i < 11; i++)
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["username"] = "admin",
                ["password"] = "wrong"
            });
            using var resp = await client.PostAsync("/Admin/Giris", content);
            lastStatus = resp.StatusCode;
            if (lastStatus == HttpStatusCode.TooManyRequests)
                break;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, lastStatus);
    }

    [Fact]
    public async Task HomeError_RendersErrorViewWithNoStoreCacheControl()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient();

        using var response = await client.GetAsync("/Home/Error");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SitemapXml_ReturnsValidXmlWithAllTaskSlugs()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient();

        using var response = await client.GetAsync("/sitemap.xml");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/xml", response.Content.Headers.ContentType?.MediaType);

        string xml = await response.Content.ReadAsStringAsync();
        Assert.Contains("/Akademi/Gorev/sadece-if", xml);
        Assert.Contains("/Akademi/Gorev/karma-degerlendirme-2", xml);
        Assert.Contains("/Home/Privacy", xml);
    }

    [Fact]
    public async Task StaticAssets_LoveWasm_IncludesCacheControlHeader()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient();

        using var wasm = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/love/love.wasm"));
        Assert.Equal(HttpStatusCode.OK, wasm.StatusCode);
        Assert.Contains("max-age=604800", wasm.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SecurityTxt_ReturnsRfc9116ContactAndPolicy()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient();

        using var response = await client.GetAsync("/.well-known/security.txt");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Contact:", body);
        Assert.Contains("Expires:", body);
    }

    [Fact]
    public async Task Certificate_RedirectsWhenTask10NotCompleted()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient();

        using var response = await client.GetAsync("/Akademi/Sertifika");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task ForwardedHeaders_SpoofedXForwardedFor_DoesNotBypassAuthRateLimit()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        HttpStatusCode lastStatus = HttpStatusCode.OK;
        for (int i = 0; i < 11; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/Admin/Giris")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["username"] = "admin",
                    ["password"] = "wrong"
                })
            };
            req.Headers.Add("X-Forwarded-For", $"203.0.113.{i + 1}");
            using var resp = await client.SendAsync(req);
            lastStatus = resp.StatusCode;
            if (lastStatus == HttpStatusCode.TooManyRequests)
                break;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, lastStatus);
    }

    [Fact]
    public void PostgresConnectionFactory_NonUriConnectionString_EnforcesSslAndPooling()
    {
        string normalized = ProjectA.Data.Postgres.PostgresConnectionFactory.NormalizeConnectionString(
            "Host=ep-test.eu-central-1.aws.neon.tech;Database=neondb;Username=owner;Password=secret");

        var parsed = new Npgsql.NpgsqlConnectionStringBuilder(normalized);
        Assert.Equal(Npgsql.SslMode.Require, parsed.SslMode);
        Assert.True(parsed.Pooling);
        Assert.Equal(20, parsed.MaxPoolSize);
        Assert.Equal(15, parsed.Timeout);
    }
}
