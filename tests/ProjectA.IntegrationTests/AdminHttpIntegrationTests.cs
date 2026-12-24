using System.Net;
using Microsoft.Extensions.DependencyInjection;
using ProjectA.Data.Repositories.Abstractions;
using ProjectA.IntegrationTests.Infrastructure;
using ProjectA.Services.Abstractions;
using ProjectA.Services.DTOs;
using Xunit;

namespace ProjectA.IntegrationTests;

public sealed class AdminHttpIntegrationTests
{
    [Fact]
    public async Task AdminPanel_Unauthenticated_RedirectsToAdminLogin()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        using var response = await client.GetAsync("/Admin/Panel");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Admin/Giris", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task AdminLogin_MissingAntiforgeryToken_Returns400BadRequest()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = PuskulWebApplicationFactory.DefaultTestAdminUser,
            ["password"] = PuskulWebApplicationFactory.DefaultTestAdminPassword
        });

        using var response = await client.PostAsync("/Admin/Giris", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AdminLogin_HoneypotTriggered_RejectsAuthentication()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        string token = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Admin/Giris");
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["username"] = PuskulWebApplicationFactory.DefaultTestAdminUser,
            ["password"] = PuskulWebApplicationFactory.DefaultTestAdminPassword,
            ["website"] = "https://spam-bot.invalid"
        });

        using var loginResponse = await client.PostAsync("/Admin/Giris", content);
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        using var panelResponse = await client.GetAsync("/Admin/Panel");
        Assert.Equal(HttpStatusCode.Redirect, panelResponse.StatusCode);
        Assert.Equal("/Admin/Giris", panelResponse.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task AdminLogin_ValidCredentials_AccessesPanel_ExportsExcel_AndLogsOut()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        string token = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Admin/Giris");
        using var loginContent = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["username"] = PuskulWebApplicationFactory.DefaultTestAdminUser,
            ["password"] = PuskulWebApplicationFactory.DefaultTestAdminPassword
        });

        using var loginResponse = await client.PostAsync("/Admin/Giris", loginContent);
        Assert.Equal(HttpStatusCode.Redirect, loginResponse.StatusCode);
        Assert.Equal("/Admin/Panel", loginResponse.Headers.Location?.OriginalString);

        using var panelResponse = await client.GetAsync("/Admin/Panel");
        Assert.Equal(HttpStatusCode.OK, panelResponse.StatusCode);
        Assert.Contains("no-store", panelResponse.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        using var excelResponse = await client.GetAsync("/Admin/ExportExcel");
        Assert.Equal(HttpStatusCode.OK, excelResponse.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", excelResponse.Content.Headers.ContentType?.MediaType);
        byte[] xlsxBytes = await excelResponse.Content.ReadAsByteArrayAsync();
        Assert.True(xlsxBytes.Length > 100);
        Assert.Equal((byte)'P', xlsxBytes[0]);
        Assert.Equal((byte)'K', xlsxBytes[1]);

        using var anonExcelResponse = await client.GetAsync("/Admin/ExportExcel?anon=1");
        Assert.Equal(HttpStatusCode.OK, anonExcelResponse.StatusCode);
        Assert.Contains("anonim", anonExcelResponse.Content.Headers.ContentDisposition?.FileName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        byte[] anonXlsxBytes = await anonExcelResponse.Content.ReadAsByteArrayAsync();
        Assert.True(anonXlsxBytes.Length > 100);
        Assert.Equal((byte)'P', anonXlsxBytes[0]);
        Assert.Equal((byte)'K', anonXlsxBytes[1]);

        string logoutToken = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Admin/Panel");
        using var logoutContent = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = logoutToken
        });
        using var logoutResponse = await client.PostAsync("/Admin/Cikis", logoutContent);
        Assert.Equal(HttpStatusCode.Redirect, logoutResponse.StatusCode);

        using var afterLogout = await client.GetAsync("/Admin/Panel");
        Assert.Equal(HttpStatusCode.Redirect, afterLogout.StatusCode);
        Assert.Equal("/Admin/Giris", afterLogout.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task AdminSession_SecurityStampRotation_ImmediatelyRevokesCookie()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        string token = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Admin/Giris");
        using var loginContent = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["username"] = PuskulWebApplicationFactory.DefaultTestAdminUser,
            ["password"] = PuskulWebApplicationFactory.DefaultTestAdminPassword
        });
        using var loginResponse = await client.PostAsync("/Admin/Giris", loginContent);
        Assert.Equal(HttpStatusCode.Redirect, loginResponse.StatusCode);

        using var panelBefore = await client.GetAsync("/Admin/Panel");
        Assert.Equal(HttpStatusCode.OK, panelBefore.StatusCode);

        var teacherRepo = factory.Services.GetRequiredService<ITeacherRepository>();
        var admin = teacherRepo.GetByEmail("admin@puskul.local");
        Assert.NotNull(admin);
        teacherRepo.RotateSecurityStamp(admin!.Id, Guid.NewGuid().ToString("N"));

        using var panelAfter = await client.GetAsync("/Admin/Panel");
        Assert.Equal(HttpStatusCode.Redirect, panelAfter.StatusCode);
        Assert.Equal("/Admin/Giris", panelAfter.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Admin_StudentDetail_ResetProgress_AndDeleteStudent_WorkEndToEnd()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        // Seed a student with 1 completed task
        var studentService = factory.Services.GetRequiredService<IStudentSessionService>();
        var joined = studentService.StartResearchSession("Ayşe Demir", "6. Sınıf", "Genel Yetenek");
        Assert.True(joined.Success);
        int studentId = joined.Data!.StudentId;
        Assert.True(studentService.RecordTelemetry(studentId, new TelemetryEventDto
        {
            TaskId = 1,
            EventType = "complete",
            ElapsedSeconds = 20
        }));

        // Sign in as Admin
        string loginToken = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Admin/Giris");
        using var loginContent = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = loginToken,
            ["username"] = PuskulWebApplicationFactory.DefaultTestAdminUser,
            ["password"] = PuskulWebApplicationFactory.DefaultTestAdminPassword
        });
        using var loginResp = await client.PostAsync("/Admin/Giris", loginContent);
        Assert.Equal(HttpStatusCode.Redirect, loginResp.StatusCode);

        // View StudentDetail
        using var detailResp = await client.GetAsync($"/Admin/Ogrenci/{studentId}");
        Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
        Assert.Contains("no-store", detailResp.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        string detailHtml = WebUtility.HtmlDecode(await detailResp.Content.ReadAsStringAsync());
        Assert.Contains("Ayşe Demir", detailHtml);

        // Missing CSRF on DeleteStudent must return 400
        using var deleteNoCsrf = await client.PostAsync($"/Admin/Ogrenci/{studentId}/Sil", new FormUrlEncodedContent(Array.Empty<KeyValuePair<string, string>>()));
        Assert.Equal(HttpStatusCode.BadRequest, deleteNoCsrf.StatusCode);

        // ResetStudentProgress with CSRF
        string panelToken = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Admin/Panel");
        using var resetContent = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = panelToken
        });
        using var resetResp = await client.PostAsync($"/Admin/Ogrenci/{studentId}/Sifirla", resetContent);
        Assert.Equal(HttpStatusCode.Redirect, resetResp.StatusCode);
        Assert.Equal("/Admin/Panel", resetResp.Headers.Location?.OriginalString);
        Assert.Empty(studentService.GetStudentState(studentId)!.CompletedTaskIds);

        // DeleteStudent with CSRF
        string panelToken2 = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Admin/Panel");
        using var deleteContent = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = panelToken2
        });
        using var deleteResp = await client.PostAsync($"/Admin/Ogrenci/{studentId}/Sil", deleteContent);
        Assert.Equal(HttpStatusCode.Redirect, deleteResp.StatusCode);
        Assert.Equal("/Admin/Panel", deleteResp.Headers.Location?.OriginalString);
        Assert.Null(studentService.GetStudentState(studentId));

        // Non-existent StudentDetail redirects cleanly to /Admin/Panel
        using var missingDetailResp = await client.GetAsync($"/Admin/Ogrenci/{studentId}");
        Assert.Equal(HttpStatusCode.Redirect, missingDetailResp.StatusCode);
        Assert.Equal("/Admin/Panel", missingDetailResp.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task AdminPanel_NonAdminRoleUser_IsDeniedAccess()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        // Seed a verified Teacher (non-Admin) account
        var authService = factory.Services.GetRequiredService<ITeacherAuthService>();
        authService.EnsureVerifiedTeacher("Normal Teacher", "teacher-only@puskul.local", "TeacherPass99!", role: "Teacher");

        string loginToken = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Admin/Giris");
        using var loginContent = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = loginToken,
            ["username"] = "teacher-only@puskul.local",
            ["password"] = "TeacherPass99!"
        });
        using var loginResp = await client.PostAsync("/Admin/Giris", loginContent);
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        string loginHtml = System.Net.WebUtility.HtmlDecode(await loginResp.Content.ReadAsStringAsync());
        Assert.Contains("Kullanıcı adı veya şifre hatalı.", loginHtml);

        // Non-Admin rejected at login -> /Admin/Panel redirects to /Admin/Giris
        using var panelResp = await client.GetAsync("/Admin/Panel");
        Assert.Equal(HttpStatusCode.Redirect, panelResp.StatusCode);
        Assert.Contains("/Admin/Giris", panelResp.Headers.Location?.OriginalString ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        // Non-Admin authenticated cookie must NOT bypass sequential task locks
        using var lockedTaskResp = await client.GetAsync("/Akademi/Gorev/buyuk-kapi-finali");
        Assert.Equal(HttpStatusCode.Redirect, lockedTaskResp.StatusCode);
        Assert.Equal("/Academy", lockedTaskResp.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Production_UnconfiguredSmtpEmailSender_FailsClosed()
    {
        using var factory = new PuskulWebApplicationFactory(environmentName: "Production");
        var emailSender = factory.Services.GetRequiredService<IEmailSender>();

        bool sent = await emailSender.SendSecurityCodeAsync(
            "admin@puskul.local",
            "Admin",
            "123456",
            EmailCodePurpose.PasswordReset);

        Assert.False(sent);
    }

    [Fact]
    public void PostgresConnectionFactory_ProductionSslGuard_BlocksRemoteDisableAndAllowsLoopback()
    {
        Assert.Throws<InvalidOperationException>(() =>
            ProjectA.Data.Postgres.PostgresConnectionFactory.NormalizeConnectionString(
                "postgresql://user:pass@ep-cool-123.eu-central-1.aws.neon.tech/neondb?sslmode=disable",
                isProduction: true));

        Assert.Throws<InvalidOperationException>(() =>
            ProjectA.Data.Postgres.PostgresConnectionFactory.NormalizeConnectionString(
                "Host=ep-cool-123.eu-central-1.aws.neon.tech;Database=neondb;Username=user;Password=pass;SSL Mode=Disable",
                isProduction: true));

        Assert.Throws<InvalidOperationException>(() =>
            ProjectA.Data.Postgres.PostgresConnectionFactory.NormalizeConnectionString(
                "postgresql://user:pass@ep-cool-123.eu-central-1.aws.neon.tech/neondb?sslmode=prefer",
                isProduction: true));

        string validVerifyFull = ProjectA.Data.Postgres.PostgresConnectionFactory.NormalizeConnectionString(
            "postgresql://user:pass@ep-cool-123.eu-central-1.aws.neon.tech/neondb?sslmode=verify-full",
            isProduction: true);
        Assert.Contains("SSL Mode=VerifyFull", validVerifyFull, StringComparison.OrdinalIgnoreCase);

        string localCi = ProjectA.Data.Postgres.PostgresConnectionFactory.NormalizeConnectionString(
            "postgresql://puskul_test:pass@localhost:5432/puskul_test_db?sslmode=disable",
            isProduction: true);
        Assert.Contains("Host=localhost", localCi, StringComparison.OrdinalIgnoreCase);
    }
}
