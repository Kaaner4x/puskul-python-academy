using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace ProjectA.IntegrationTests.Infrastructure;

public sealed class PuskulWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string DefaultTestAdminUser = "admin";
    public const string DefaultTestAdminPassword = "StrongTestAdminPass!2026";

    private readonly string _environmentName;
    private readonly string _adminUsername;
    private readonly string _adminPassword;
    private readonly string _tempDir;
    private readonly string? _externalDbPath;
    private readonly string? _postgresUrl;
    private readonly bool _ownsTempDir;

    public string DatabasePath => _externalDbPath ?? Path.Combine(_tempDir, "puskul-test.db");

    public PuskulWebApplicationFactory(
        string environmentName = "Production",
        string adminUsername = DefaultTestAdminUser,
        string adminPassword = DefaultTestAdminPassword,
        string? existingDbPath = null,
        string? postgresUrl = null)
    {
        _environmentName = environmentName;
        _adminUsername = adminUsername;
        _adminPassword = adminPassword;
        _externalDbPath = existingDbPath;
        _postgresUrl = postgresUrl;
        _tempDir = Path.Combine(Path.GetTempPath(), $"puskul-it-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _ownsTempDir = true;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        string keysDir = Path.Combine(_tempDir, "keys");
        string effectivePostgresUrl = _postgresUrl ?? string.Empty;
        builder.UseEnvironment(_environmentName);
        builder.UseSetting("DATABASE_URL", effectivePostgresUrl);
        builder.UseSetting("ConnectionStrings:Postgres", string.Empty);
        builder.UseSetting("PUSKUL_ALLOW_SQLITE", string.IsNullOrWhiteSpace(effectivePostgresUrl) ? "true" : "false");
        builder.UseSetting("PUSKUL_DB_PATH", DatabasePath);
        builder.UseSetting("PUSKUL_KEYS_PATH", keysDir);
        builder.UseSetting("ADMIN_USERNAME", _adminUsername);
        builder.UseSetting("ADMIN_PASSWORD", _adminPassword);

        builder.ConfigureAppConfiguration((_, configBuilder) =>
        {
            var overrides = new Dictionary<string, string?>
            {
                ["DATABASE_URL"] = effectivePostgresUrl,
                ["ConnectionStrings:Postgres"] = string.Empty,
                ["PUSKUL_ALLOW_SQLITE"] = string.IsNullOrWhiteSpace(effectivePostgresUrl) ? "true" : "false",
                ["PUSKUL_DB_PATH"] = DatabasePath,
                ["PUSKUL_KEYS_PATH"] = keysDir,
                ["ADMIN_USERNAME"] = _adminUsername,
                ["ADMIN_PASSWORD"] = _adminPassword
            };
            configBuilder.AddInMemoryCollection(overrides);
        });
    }

    public HttpClient CreateHttpsClient(bool allowAutoRedirect = false, bool handleCookies = true)
    {
        return CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = allowAutoRedirect,
            HandleCookies = handleCookies
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && _ownsTempDir)
        {
            SqliteConnection.ClearAllPools();
            try
            {
                if (Directory.Exists(_tempDir))
                    Directory.Delete(_tempDir, recursive: true);
            }
            catch
            {
                // Best-effort cleanup of temp SQLite files on Windows.
            }
        }
    }
}
