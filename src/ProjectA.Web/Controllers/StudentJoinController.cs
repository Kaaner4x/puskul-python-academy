using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ProjectA.Services.Abstractions;
using ProjectA.Services.DTOs;
using ProjectA.Web.Configuration;

namespace ProjectA.Web.Controllers;

public sealed class StudentJoinController : Controller
{
    private readonly IStudentSessionService _studentService;
    private readonly ICurriculumService _curriculumService;
    private readonly IStudentCookieAccessor _cookieAccessor;

    public StudentJoinController(
        IStudentSessionService studentService,
        ICurriculumService curriculumService,
        IStudentCookieAccessor cookieAccessor)
    {
        _studentService = studentService;
        _curriculumService = curriculumService;
        _cookieAccessor = cookieAccessor;
    }

    public const string VersionCookieName = "puskul_exp_ver";

    [HttpGet("/v1")]
    public IActionResult JoinV1() => RenderJoinWithVersion("V1");

    [HttpGet("/v2")]
    public IActionResult JoinV2() => RenderJoinWithVersion("V2");

    [HttpGet("/Katil")]
    [HttpGet("/teste-katil")]
    public IActionResult Index(string? v = null)
    {
        string version = !string.IsNullOrWhiteSpace(v)
            ? NormalizeVersion(v)
            : NormalizeVersion(Request.Cookies[VersionCookieName]);
        return RenderJoinWithVersion(version);
    }

    private IActionResult RenderJoinWithVersion(string version)
    {
        var activeId = _cookieAccessor.ReadSignedStudentId(Request);
        var activeStudent = activeId.HasValue ? _studentService.GetStudentState(activeId.Value) : null;
        if (activeStudent == null)
        {
            WriteVersionCookie(version);
        }

        bool versionMismatch = activeStudent != null
            && !string.Equals(activeStudent.ExperimentVersion, version, StringComparison.OrdinalIgnoreCase);

        ViewData["ActiveStudent"] = activeStudent;
        ViewData["ExperimentVersion"] = version;
        ViewData["VersionMismatch"] = versionMismatch;
        ViewData["TotalTaskCount"] = _curriculumService.GetTotalTaskCount();
        return View("Index");
    }

    [EnableRateLimiting("join")]
    [HttpPost("/Katil")]
    public IActionResult Index(
        string? fullName,
        string gradeSection,
        string fieldArea,
        string? customGrade = null,
        string? customFieldArea = null,
        string? experimentVersion = null)
    {
        string version = !string.IsNullOrWhiteSpace(experimentVersion)
            ? NormalizeVersion(experimentVersion)
            : NormalizeVersion(Request.Cookies[VersionCookieName]);

        var result = _studentService.StartResearchSession(fullName, gradeSection, fieldArea, customGrade, customFieldArea, version);
        if (!result.Success || result.Data == null)
        {
            var activeId = _cookieAccessor.ReadSignedStudentId(Request);
            var activeStudent = activeId.HasValue ? _studentService.GetStudentState(activeId.Value) : null;
            if (activeStudent == null)
            {
                WriteVersionCookie(version);
            }

            bool versionMismatch = activeStudent != null
                && !string.Equals(activeStudent.ExperimentVersion, version, StringComparison.OrdinalIgnoreCase);

            ViewData["ActiveStudent"] = activeStudent;
            ViewData["VersionMismatch"] = versionMismatch;
            ViewData["Error"] = result.ErrorMessage;
            ViewData["FullName"] = fullName;
            ViewData["GradeSection"] = gradeSection;
            ViewData["FieldArea"] = fieldArea;
            ViewData["CustomGrade"] = customGrade;
            ViewData["CustomFieldArea"] = customFieldArea;
            ViewData["ExperimentVersion"] = version;
            ViewData["TotalTaskCount"] = _curriculumService.GetTotalTaskCount();
            return View();
        }

        _cookieAccessor.WriteSignedStudentId(HttpContext, result.Data.StudentId);
        WriteVersionCookie(result.Data.ExperimentVersion);
        return Redirect("/Akademi");
    }

    private static string NormalizeVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "V1";
        string cleaned = raw.Trim().ToUpperInvariant();
        return cleaned is "V2" or "2" ? "V2" : "V1";
    }

    private void WriteVersionCookie(string version)
    {
        Response.Cookies.Append(VersionCookieName, version, new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps,
            Path = "/",
            Expires = DateTimeOffset.UtcNow.AddDays(30)
        });
    }

    [HttpPost("/Katil/Cikis")]
    public IActionResult LeaveClassroom(string? returnVersion = null)
    {
        _cookieAccessor.ClearStudentCookie(Response);
        if (!string.IsNullOrWhiteSpace(returnVersion))
        {
            string normalized = NormalizeVersion(returnVersion);
            WriteVersionCookie(normalized);
            return Redirect(normalized == "V2" ? "/v2" : "/v1");
        }
        return Redirect("/Katil");
    }

    [HttpGet("/api/student/state")]
    public IActionResult GetState()
    {
        var studentId = _cookieAccessor.ReadSignedStudentId(Request);
        if (!studentId.HasValue) return Ok(new { active = false });

        var state = _studentService.GetStudentState(studentId.Value);
        if (state == null)
        {
            _cookieAccessor.ClearStudentCookie(Response);
            return Ok(new { active = false });
        }

        return Ok(new
        {
            active = true,
            studentId = state.StudentId,
            fullName = state.FullName,
            gradeSection = state.GradeSection,
            fieldArea = state.FieldArea,
            experimentVersion = state.ExperimentVersion,
            classroomName = state.ClassroomName,
            joinCode = state.JoinCode,
            maxUnlockedChapter = state.MaxUnlockedChapter,
            completedTaskIds = state.CompletedTaskIds,
            totalTasks = _curriculumService.GetTotalTaskCount(),
            announcementText = state.AnnouncementText,
            targetStartTask = state.TargetStartTask,
            targetEndTask = state.TargetEndTask,
            targetDueDateUtc = state.TargetDueDateUtc,
            showLeaderboard = state.ShowLeaderboard
        });
    }

    [EnableRateLimiting("telemetry")]
    [IgnoreAntiforgeryToken]
    [HttpPost("/api/telemetry/event")]
    public IActionResult RecordTelemetry([FromBody] TelemetryEventDto? dto)
    {
        var studentId = _cookieAccessor.ReadSignedStudentId(Request);
        if (!studentId.HasValue || dto == null)
        {
            return Ok(new { recorded = false });
        }

        if (!_studentService.IsTaskUnlockedForStudent(studentId.Value, dto.TaskId))
        {
            return StatusCode(403, new { recorded = false });
        }

        bool ok = _studentService.RecordTelemetry(studentId.Value, dto);
        return Ok(new { recorded = ok });
    }
}
