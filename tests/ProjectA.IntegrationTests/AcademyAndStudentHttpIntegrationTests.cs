using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ProjectA.IntegrationTests.Infrastructure;
using Xunit;

namespace ProjectA.IntegrationTests;

public sealed class AcademyAndStudentHttpIntegrationTests
{
    [Theory]
    [InlineData("/Akademi/Gorev/5")]
    [InlineData("/Akademi/Gorev/olmayan-slug")]
    [InlineData("/Akademi/Gorev/ilk-karar?id=1")]
    [InlineData("/Akademi/Gorev/ilk-karar?taskId=1")]
    [InlineData("/Akademi/Gorev/ilk-karar?gorev=1")]
    public async Task Academy_InvalidOrNumericSlugOrQueryParams_RedirectsToAcademyIndex(string path)
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Academy", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Academy_GuestSequentialLock_BlocksLockedTask_UnlocksAfterValidCompletion()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        using var task1Resp = await client.GetAsync("/Akademi/Gorev/sadece-if");
        Assert.Equal(HttpStatusCode.OK, task1Resp.StatusCode);

        using var task2Locked = await client.GetAsync("/Akademi/Gorev/if-else");
        Assert.Equal(HttpStatusCode.Redirect, task2Locked.StatusCode);
        Assert.Equal("/Academy", task2Locked.Headers.Location?.OriginalString);

        // Skipping ahead via API must be rejected with 403
        using var skipResp = await client.PostAsJsonAsync("/api/academy/complete", new { taskId = 2 });
        Assert.Equal(HttpStatusCode.Forbidden, skipResp.StatusCode);

        // Completing task 1 unlocks task 2 via signed cookie
        using var complete1Resp = await client.PostAsJsonAsync("/api/academy/complete", new { taskId = 1 });
        Assert.Equal(HttpStatusCode.OK, complete1Resp.StatusCode);

        using var task2Unlocked = await client.GetAsync("/Akademi/Gorev/if-else");
        Assert.Equal(HttpStatusCode.OK, task2Unlocked.StatusCode);

        // Task 3 must still remain locked
        using var task3Locked = await client.GetAsync("/Akademi/Gorev/if-else-if-else");
        Assert.Equal(HttpStatusCode.Redirect, task3Locked.StatusCode);
    }

    [Fact]
    public async Task StudentJoin_TelemetryAndSequentialTaskUnlock_WorksEndToEnd()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        string token = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Katil");
        using var joinContent = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["fullName"] = "Zeynep Kaya",
            ["gradeSection"] = "6. Sınıf",
            ["fieldArea"] = "Genel Yetenek"
        });

        using var joinResp = await client.PostAsync("/Katil", joinContent);
        Assert.Equal(HttpStatusCode.Redirect, joinResp.StatusCode);
        Assert.Equal("/Akademi", joinResp.Headers.Location?.OriginalString);

        using var stateResp = await client.GetAsync("/api/student/state");
        Assert.Equal(HttpStatusCode.OK, stateResp.StatusCode);
        using var stateDoc = JsonDocument.Parse(await stateResp.Content.ReadAsStringAsync());
        Assert.True(stateDoc.RootElement.GetProperty("active").GetBoolean());
        Assert.Equal("Zeynep Kaya", stateDoc.RootElement.GetProperty("fullName").GetString());

        // Task 2 is locked for newly joined student
        using var task2Locked = await client.GetAsync("/Akademi/Gorev/if-else");
        Assert.Equal(HttpStatusCode.Redirect, task2Locked.StatusCode);

        // Record task 1 completion telemetry
        using var telemetryResp = await client.PostAsJsonAsync("/api/telemetry/event", new
        {
            taskId = 1,
            eventType = "complete",
            elapsedSeconds = 18
        });
        Assert.Equal(HttpStatusCode.OK, telemetryResp.StatusCode);
        using var telDoc = JsonDocument.Parse(await telemetryResp.Content.ReadAsStringAsync());
        Assert.True(telDoc.RootElement.GetProperty("recorded").GetBoolean());

        // Now Task 2 is unlocked on the server
        using var task2Unlocked = await client.GetAsync("/Akademi/Gorev/if-else");
        Assert.Equal(HttpStatusCode.OK, task2Unlocked.StatusCode);
    }

    [Fact]
    public async Task VersionRoutes_V1AndV2_PersistStudentVersionAndRenderAppropriateLessonVideo()
    {
        using var factory = new PuskulWebApplicationFactory();

        // V1: segmented video per task (auto-opens on Task 1 and Task 2)
        using var clientV1 = factory.CreateHttpsClient(allowAutoRedirect: false);
        string v1Token = await AntiforgeryTestHelper.FetchVerificationTokenAsync(clientV1, "/v1");
        using var joinV1 = await clientV1.PostAsync("/Katil", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = v1Token,
            ["fullName"] = "Ali V1",
            ["gradeSection"] = "5. Sınıf",
            ["fieldArea"] = "Genel Yetenek",
            ["experimentVersion"] = "V1"
        }));
        Assert.Equal(HttpStatusCode.Redirect, joinV1.StatusCode);

        using var v1State = await clientV1.GetAsync("/api/student/state");
        using var v1Doc = JsonDocument.Parse(await v1State.Content.ReadAsStringAsync());
        Assert.Equal("V1", v1Doc.RootElement.GetProperty("experimentVersion").GetString());
        Assert.Equal(6, v1Doc.RootElement.GetProperty("totalTasks").GetInt32());

        using var v1Task1 = await clientV1.GetAsync("/Akademi/Gorev/sadece-if");
        string v1Html = await v1Task1.Content.ReadAsStringAsync();
        Assert.Contains("data-video-key=\"v1-task-1\"", v1Html);
        Assert.Contains("data-video-auto-open=\"true\"", v1Html);

        // V2: single combined video (auto-opens on Task 1, replayable on Task 2)
        using var clientV2 = factory.CreateHttpsClient(allowAutoRedirect: false);
        string v2Token = await AntiforgeryTestHelper.FetchVerificationTokenAsync(clientV2, "/v2");
        using var joinV2 = await clientV2.PostAsync("/Katil", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = v2Token,
            ["fullName"] = "Ayse V2",
            ["gradeSection"] = "5. Sınıf",
            ["fieldArea"] = "Genel Yetenek",
            ["experimentVersion"] = "V2"
        }));
        Assert.Equal(HttpStatusCode.Redirect, joinV2.StatusCode);

        using var v2State = await clientV2.GetAsync("/api/student/state");
        using var v2Doc = JsonDocument.Parse(await v2State.Content.ReadAsStringAsync());
        Assert.Equal("V2", v2Doc.RootElement.GetProperty("experimentVersion").GetString());

        using var v2Task1 = await clientV2.GetAsync("/Akademi/Gorev/sadece-if");
        string v2Html = await v2Task1.Content.ReadAsStringAsync();
        Assert.Contains("data-video-key=\"v2-combined\"", v2Html);
        Assert.Contains("data-video-auto-open=\"true\"", v2Html);
        Assert.Contains("data-chapter-seconds=\"0\"", v2Html);
        Assert.Contains("data-chapter-seconds=\"33\"", v2Html);
        Assert.Contains("data-chapter-seconds=\"68\"", v2Html);
        Assert.Contains("data-chapter-seconds=\"104\"", v2Html);
        Assert.Contains("aria-pressed=\"true\"", v2Html);
        Assert.Contains("id=\"lessonVideoLoader\"", v2Html);
        Assert.DoesNotContain("pyGuideReplayBtn", v2Html);
        Assert.DoesNotContain("İpucu Turu", v2Html);
    }

    [Fact]
    public async Task VersionMismatch_ActiveV1StudentVisitingV2_DoesNotOverwriteCookieAndShowsMismatchNotice()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        // Guest on /Akademi sees guestJoinBanner
        using var guestAcademy = await client.GetAsync("/Akademi");
        string guestHtml = await guestAcademy.Content.ReadAsStringAsync();
        Assert.Contains("id=\"guestJoinBanner\"", guestHtml);

        // Join as V1 student
        string v1Token = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/v1");
        using var joinV1 = await client.PostAsync("/Katil", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = v1Token,
            ["fullName"] = "Mert V1",
            ["gradeSection"] = "6. Sınıf",
            ["fieldArea"] = "Genel Yetenek",
            ["experimentVersion"] = "V1"
        }));
        Assert.Equal(HttpStatusCode.Redirect, joinV1.StatusCode);

        // Logged-in student on /Akademi does NOT see guestJoinBanner
        using var studentAcademy = await client.GetAsync("/Akademi");
        string studentAcademyHtml = await studentAcademy.Content.ReadAsStringAsync();
        Assert.DoesNotContain("id=\"guestJoinBanner\"", studentAcademyHtml);

        // Active V1 student visits /v2 -> must NOT overwrite version cookie and must render mismatch warning
        using var v2Visit = await client.GetAsync("/v2");
        Assert.Equal(HttpStatusCode.OK, v2Visit.StatusCode);
        if (v2Visit.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            Assert.DoesNotContain(setCookies, c => c.Contains("puskul_exp_ver=V2", StringComparison.OrdinalIgnoreCase));
        }
        string v2VisitHtml = await v2Visit.Content.ReadAsStringAsync();
        Assert.Contains("Mert V1", v2VisitHtml);
        Assert.DoesNotContain("Versiyon 1", v2VisitHtml);
        Assert.DoesNotContain("Versiyon 2", v2VisitHtml);
        Assert.Contains("name=\"returnVersion\" value=\"V2\"", v2VisitHtml);

        // Failed POST /Katil with experimentVersion=V2 must NOT overwrite active V1 student's cookie and must keep active session notice
        string invalidPostToken = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/v2");
        using var invalidJoinResp = await client.PostAsync("/Katil", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = invalidPostToken,
            ["fullName"] = "Mert V2 Deneme",
            ["gradeSection"] = "__other__",
            ["customGrade"] = "",
            ["fieldArea"] = "Genel Yetenek",
            ["experimentVersion"] = "V2"
        }));
        Assert.Equal(HttpStatusCode.OK, invalidJoinResp.StatusCode);
        if (invalidJoinResp.Headers.TryGetValues("Set-Cookie", out var invalidSetCookies))
        {
            Assert.DoesNotContain(invalidSetCookies, c => c.Contains("puskul_exp_ver=V2", StringComparison.OrdinalIgnoreCase));
        }
        string invalidJoinHtml = await invalidJoinResp.Content.ReadAsStringAsync();
        Assert.Contains("Mert V1", invalidJoinHtml);
        Assert.DoesNotContain("Versiyon 1", invalidJoinHtml);
        Assert.DoesNotContain("Versiyon 2", invalidJoinHtml);
        Assert.Contains("name=\"returnVersion\" value=\"V2\"", invalidJoinHtml);

        // Active V1 student still gets V1 video on Task 1
        using var task1Resp = await client.GetAsync("/Akademi/Gorev/sadece-if");
        string task1Html = await task1Resp.Content.ReadAsStringAsync();
        Assert.Contains("data-video-key=\"v1-task-1\"", task1Html);
        Assert.DoesNotContain("id=\"pyAssessmentBanner\"", task1Html);

        // Leaving with returnVersion=V2 redirects cleanly to /v2
        string leaveToken = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/v2");
        using var leaveResp = await client.PostAsync("/Katil/Cikis", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = leaveToken,
            ["returnVersion"] = "V2"
        }));
        Assert.Equal(HttpStatusCode.Redirect, leaveResp.StatusCode);
        Assert.Equal("/v2", leaveResp.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task AssessmentTasks_RenderAssessmentBanner_AndHideVideoModal()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        for (int taskId = 1; taskId <= 4; taskId++)
        {
            using var completeResp = await client.PostAsJsonAsync("/api/academy/complete", new { taskId });
            Assert.Equal(HttpStatusCode.OK, completeResp.StatusCode);
        }

        using var task5Resp = await client.GetAsync("/Akademi/Gorev/karma-degerlendirme-1");
        Assert.Equal(HttpStatusCode.OK, task5Resp.StatusCode);
        string task5Html = await task5Resp.Content.ReadAsStringAsync();
        Assert.Contains("id=\"pyAssessmentBanner\"", task5Html);
        Assert.Contains("Değerlendirme Bölümü", task5Html);
        Assert.DoesNotContain("id=\"lessonVideoModal\"", task5Html);
    }

    [Fact]
    public async Task TamperedStudentCookie_IsRejectedSafely()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false, handleCookies: false);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/student/state");
        request.Headers.Add("Cookie", "puskul_student_session=tampered-invalid-payload");

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(doc.RootElement.GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task StudentJoin_MissingAntiforgeryToken_Returns400BadRequest()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["fullName"] = "Can Yılmaz",
            ["gradeSection"] = "6. Sınıf",
            ["fieldArea"] = "Genel Yetenek"
        });

        using var response = await client.PostAsync("/Katil", content);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task StudentJoin_LeaveClassroom_ClearsSessionCookie()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        string token = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Katil");
        using var joinContent = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["fullName"] = "Kerem Aksoy",
            ["gradeSection"] = "5. Sınıf",
            ["fieldArea"] = "Genel Yetenek"
        });
        using var joinResp = await client.PostAsync("/Katil", joinContent);
        Assert.Equal(HttpStatusCode.Redirect, joinResp.StatusCode);

        string leaveToken = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Katil");
        using var leaveContent = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = leaveToken
        });
        using var leaveResp = await client.PostAsync("/Katil/Cikis", leaveContent);
        Assert.Equal(HttpStatusCode.Redirect, leaveResp.StatusCode);
        Assert.Equal("/Katil", leaveResp.Headers.Location?.OriginalString);

        using var stateResp = await client.GetAsync("/api/student/state");
        Assert.Equal(HttpStatusCode.OK, stateResp.StatusCode);
        using var doc = JsonDocument.Parse(await stateResp.Content.ReadAsStringAsync());
        Assert.False(doc.RootElement.GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task TamperedAcademyProgressCookie_KeepsLockedTaskBlocked()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false, handleCookies: false);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/Akademi/Gorev/karsilastirmalar");
        request.Headers.Add("Cookie", "puskul_academy_progress=forged-cookie-value-10");

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Academy", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task StudentTelemetry_LockedTask_Returns403ForbiddenAndDoesNotRecord()
    {
        using var factory = new PuskulWebApplicationFactory();
        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        string token = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Katil");
        using var joinContent = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["fullName"] = "Elif Arslan",
            ["gradeSection"] = "7. Sınıf",
            ["fieldArea"] = "Genel Yetenek"
        });
        using var joinResp = await client.PostAsync("/Katil", joinContent);
        Assert.Equal(HttpStatusCode.Redirect, joinResp.StatusCode);

        // Attempt to forge completion on locked Task 2 and Task 10 before completing Task 1
        using var lockedTask2Resp = await client.PostAsJsonAsync("/api/telemetry/event", new
        {
            taskId = 2,
            eventType = "complete",
            elapsedSeconds = 10
        });
        Assert.Equal(HttpStatusCode.Forbidden, lockedTask2Resp.StatusCode);

        using var lockedTask10Resp = await client.PostAsJsonAsync("/api/telemetry/event", new
        {
            taskId = 10,
            eventType = "complete",
            elapsedSeconds = 10
        });
        Assert.Equal(HttpStatusCode.Forbidden, lockedTask10Resp.StatusCode);

        // Verify completedTaskIds is still empty
        using var stateResp = await client.GetAsync("/api/student/state");
        Assert.Equal(HttpStatusCode.OK, stateResp.StatusCode);
        using var stateDoc = JsonDocument.Parse(await stateResp.Content.ReadAsStringAsync());
        Assert.Empty(stateDoc.RootElement.GetProperty("completedTaskIds").EnumerateArray());

        // Unlocked Task 1 telemetry succeeds and atomically updates Students.LastActiveAtUtc
        var studentRepo = factory.Services.GetRequiredService<ProjectA.Data.Repositories.Abstractions.IStudentRepository>();
        var beforeStudent = Assert.Single(studentRepo.GetAll());
        var beforeActive = beforeStudent.LastActiveAtUtc;
        await Task.Delay(25);

        using var task1Telemetry = await client.PostAsJsonAsync("/api/telemetry/event", new
        {
            taskId = 1,
            eventType = "complete",
            elapsedSeconds = 12
        });
        Assert.Equal(HttpStatusCode.OK, task1Telemetry.StatusCode);
        var afterStudent = studentRepo.GetById(beforeStudent.Id)!;
        Assert.True(afterStudent.LastActiveAtUtc > beforeActive, "RecordEvent must atomically advance Students.LastActiveAtUtc.");
    }
}
