using System.IO.Compression;
using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using ProjectA.Data.Postgres;
using ProjectA.Data.Repositories.Abstractions;
using ProjectA.Data.Repositories.InMemory;
using ProjectA.Data.Repositories.Postgres;
using ProjectA.Data.Repositories.Sqlite;
using ProjectA.Data.Sqlite;
using ProjectA.Web.Configuration;
using ProjectA.Web.HealthChecks;
using ProjectA.Web.Middleware;
using ProjectA.Services.Abstractions;
using ProjectA.Services.Implementations;

if (args.Contains("--test"))
{
    ProjectA.Web.Tests.TestRunner.RunAllTests();
    return;
}

if (args.Contains("--healthcheck"))
{
    var hcPort = Environment.GetEnvironmentVariable("PORT") ?? "8080";
    using var hcClient = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    try
    {
        using var resp = await hcClient.GetAsync($"http://127.0.0.1:{hcPort}/health/live");
        Environment.ExitCode = resp.IsSuccessStatusCode ? 0 : 1;
    }
    catch
    {
        Environment.ExitCode = 1;
    }
    return;
}

var bootEnv = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
    ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
    ?? "Development";
if (string.Equals(bootEnv, "Development", StringComparison.OrdinalIgnoreCase))
{
    DotEnvLoader.LoadIfPresent();
}

var builder = WebApplication.CreateBuilder(args);

var portEnv = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(portEnv) && int.TryParse(portEnv, out var dynamicPort))
{
    builder.WebHost.UseUrls($"http://+:{dynamicPort}");
}

builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
});

builder.Services.AddSingleton<IPythonTaskRepository, InMemoryPythonTaskRepository>();

string? postgresUrl = builder.Configuration["DATABASE_URL"]
    ?? builder.Configuration.GetConnectionString("Postgres");
bool usePostgres = !string.IsNullOrWhiteSpace(postgresUrl);
bool allowLocalSqlite = string.Equals(builder.Configuration["PUSKUL_ALLOW_SQLITE"], "true", StringComparison.OrdinalIgnoreCase);

if (!usePostgres && builder.Environment.IsProduction() && !allowLocalSqlite)
{
    throw new InvalidOperationException(
        "DATABASE_URL (Neon PostgreSQL) must be set in Production. Ephemeral SQLite fallback is disabled in Production.");
}

if (usePostgres)
{
    builder.Services.AddSingleton<IPostgresConnectionFactory>(_ => new PostgresConnectionFactory(postgresUrl!, builder.Environment.IsProduction()));
    builder.Services.AddSingleton<ITeacherRepository, PostgresTeacherRepository>();
    builder.Services.AddSingleton<IClassroomRepository, PostgresClassroomRepository>();
    builder.Services.AddSingleton<IStudentRepository, PostgresStudentRepository>();
    builder.Services.AddSingleton<IStudentProgressRepository, PostgresStudentProgressRepository>();
}
else
{
    var dbPath = builder.Configuration["PUSKUL_DB_PATH"];
    if (string.IsNullOrWhiteSpace(dbPath))
    {
        dbPath = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "puskul.db");
    }
    builder.Services.AddSingleton<ISqliteConnectionFactory>(_ => new SqliteConnectionFactory(dbPath));
    builder.Services.AddSingleton<ITeacherRepository, SqliteTeacherRepository>();
    builder.Services.AddSingleton<IClassroomRepository, SqliteClassroomRepository>();
    builder.Services.AddSingleton<IStudentRepository, SqliteStudentRepository>();
    builder.Services.AddSingleton<IStudentProgressRepository, SqliteStudentProgressRepository>();
}

builder.Services.AddSingleton<IEmailSender>(_ => new SmtpEmailSender(isProduction: builder.Environment.IsProduction()));
builder.Services.AddSingleton<ICurriculumService, CurriculumService>();
builder.Services.AddSingleton<ITeacherAuthService, TeacherAuthService>();
builder.Services.AddSingleton<IClassroomService, ClassroomService>();
builder.Services.AddSingleton<IStudentSessionService, StudentSessionService>();
builder.Services.AddSingleton<IClassroomAnalyticsService, ClassroomAnalyticsService>();
builder.Services.AddSingleton<IResearchAnalyticsService, ResearchAnalyticsService>();
builder.Services.AddSingleton<IExcelExportService, ExcelExportService>();
builder.Services.AddSingleton<IReportExportService, ReportExportService>();
builder.Services.AddSingleton<IStudentCookieAccessor, StudentCookieAccessor>();
builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(15));

var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("PuskulPythonAkademi");

if (usePostgres)
{
    builder.Services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(sp =>
        new ConfigureOptions<KeyManagementOptions>(options =>
        {
            options.XmlRepository = new PostgresXmlRepository(sp.GetRequiredService<IPostgresConnectionFactory>());
        }));
}
else
{
    var keysPath = builder.Configuration["PUSKUL_KEYS_PATH"];
    if (string.IsNullOrWhiteSpace(keysPath))
    {
        keysPath = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys");
    }
    Directory.CreateDirectory(keysPath);
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
}

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "puskul_teacher_auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.LoginPath = "/Admin/Giris";
        options.AccessDeniedPath = "/Admin/Giris";
        options.LogoutPath = "/Admin/Cikis";
        options.ExpireTimeSpan = TimeSpan.FromDays(7);
        options.SlidingExpiration = true;
        options.Events = new CookieAuthenticationEvents
        {
            OnRedirectToLogin = context =>
            {
                context.Response.Redirect("/Admin/Giris");
                return Task.CompletedTask;
            },
            OnValidatePrincipal = async context =>
            {
                var idClaim = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                if (!int.TryParse(idClaim, out int teacherId))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return;
                }

                var authService = context.HttpContext.RequestServices.GetRequiredService<ITeacherAuthService>();
                var teacher = authService.GetById(teacherId);
                var cookieStamp = context.Principal?.FindFirstValue("SecurityStamp") ?? string.Empty;

                if (teacher == null ||
                    (!string.IsNullOrEmpty(teacher.SecurityStamp) &&
                     !string.Equals(cookieStamp, teacher.SecurityStamp, StringComparison.Ordinal)))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                }
            }
        };
    });

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.AddPolicy("join", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 15,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    options.AddPolicy("telemetry", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 90,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
});

builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
    options.Preload = true;
});

builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
    [
        "application/wasm",
        "application/octet-stream",
        "image/svg+xml"
    ]);
});
builder.Services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardLimit = 1;

    string? trustedProxies = builder.Configuration["TRUSTED_PROXIES"];
    bool isRenderHosted = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RENDER"));

    if (string.Equals(trustedProxies, "*", StringComparison.Ordinal) || isRenderHosted)
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    }
    else if (!string.IsNullOrWhiteSpace(trustedProxies))
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        foreach (string entry in trustedProxies.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPAddress.TryParse(entry, out var ip))
            {
                options.KnownProxies.Add(ip);
            }
        }
    }
    else
    {
        options.ForwardedHeaders = ForwardedHeaders.None;
    }
});

var healthChecks = builder.Services.AddHealthChecks()
    .AddCheck<CurriculumHealthCheck>("curriculum", tags: ["ready"]);
if (usePostgres)
    healthChecks.AddCheck<PostgresHealthCheck>("postgres", tags: ["ready"]);
else
    healthChecks.AddCheck<SqliteHealthCheck>("sqlite", tags: ["ready"]);

var app = builder.Build();

{
    var authSeed = app.Services.GetRequiredService<ITeacherAuthService>();
    AdminBootstrapHelper.EnsureAdminAccount(authSeed, app.Configuration, app.Environment, app.Logger);

    int configuredVideos = new[]
    {
        app.Configuration["LessonVideos:V1:Task1"],
        app.Configuration["LessonVideos:V1:Task2"],
        app.Configuration["LessonVideos:V1:Task3"],
        app.Configuration["LessonVideos:V1:Task4"],
        app.Configuration["LessonVideos:V2:Combined"]
    }.Count(v => !string.IsNullOrWhiteSpace(v));

    app.Logger.LogInformation(
        "Puskul startup ready: Env={Env}, Database={Database}, Tasks={Tasks}, ConfiguredVideos={ConfiguredVideos}/5",
        app.Environment.EnvironmentName,
        usePostgres ? "NeonPostgreSQL" : "SQLiteLocal",
        app.Services.GetRequiredService<ICurriculumService>().GetTotalTaskCount(),
        configuredVideos);
}

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

if (string.IsNullOrWhiteSpace(portEnv))
{
    app.UseHttpsRedirection();
}

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseResponseCompression();

var loveRoot = Path.Combine(app.Environment.WebRootPath, "love");
if (Directory.Exists(loveRoot))
{
    var loveContentTypes = new FileExtensionContentTypeProvider();
    loveContentTypes.Mappings[".wasm"] = "application/wasm";
    loveContentTypes.Mappings[".data"] = "application/octet-stream";
    loveContentTypes.Mappings[".love"] = "application/zip";
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(loveRoot),
        RequestPath = "/love",
        ContentTypeProvider = loveContentTypes,
        OnPrepareResponse = ctx =>
        {
            ctx.Context.Response.Headers.CacheControl = "public, max-age=604800";
        }
    });
}
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
});

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();

public partial class Program { }
