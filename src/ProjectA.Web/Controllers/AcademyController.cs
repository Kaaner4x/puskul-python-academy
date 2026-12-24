using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ProjectA.Services.Abstractions;
using ProjectA.Web.Configuration;

namespace ProjectA.Web.Controllers;

public class AcademyController : Controller
{
    private readonly ICurriculumService _curriculumService;
    private readonly IStudentSessionService? _studentService;
    private readonly IStudentCookieAccessor? _cookieAccessor;
    private readonly IConfiguration? _configuration;

    public AcademyController(
        ICurriculumService curriculumService,
        IStudentSessionService? studentService = null,
        IStudentCookieAccessor? cookieAccessor = null,
        IConfiguration? configuration = null)
    {
        _curriculumService = curriculumService;
        _studentService = studentService;
        _cookieAccessor = cookieAccessor;
        _configuration = configuration;
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    [HttpGet("/Akademi")]
    [HttpGet("/Academy")]
    [HttpGet("/python-akademi")]
    public IActionResult Index()
    {
        var tasks = _curriculumService.GetAllTasks();
        int? activeStudentId = _cookieAccessor?.ReadSignedStudentId(Request);
        bool hasActiveStudent = activeStudentId.HasValue
            && _studentService?.GetStudentState(activeStudentId.Value) != null;

        ViewData["TotalTaskCount"] = _curriculumService.GetTotalTaskCount();
        ViewData["ServerMaxUnlocked"] = GetMaxUnlockedTaskIdForCurrentVisitor();
        ViewData["HasActiveStudent"] = hasActiveStudent;
        return View(tasks);
    }

    [HttpGet("/Akademi/Gorev")]
    [HttpGet("/Academy/Task")]
    public IActionResult TaskRoot()
    {
        return RedirectToAction("Index");
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    [HttpGet("/Akademi/Sertifika")]
    [HttpGet("/Academy/Certificate")]
    public IActionResult Certificate()
    {
        int totalTasks = _curriculumService.GetTotalTaskCount();
        bool isAdmin = User?.Identity?.IsAuthenticated == true && User.IsInRole("Admin");
        bool hasCompletedAll = isAdmin;
        string studentName = "Kod Kaşifi";
        string gradeSection = string.Empty;

        int? activeStudentId = _cookieAccessor?.ReadSignedStudentId(Request);
        if (activeStudentId.HasValue && _studentService != null)
        {
            var state = _studentService.GetStudentState(activeStudentId.Value);
            if (state != null)
            {
                if (!string.IsNullOrWhiteSpace(state.FullName)) studentName = state.FullName;
                gradeSection = state.GradeSection ?? string.Empty;
                if (state.CompletedTaskIds.Count >= totalTasks) hasCompletedAll = true;
            }
        }
        else if ((_cookieAccessor?.ReadSignedGuestMaxCompleted(Request) ?? 0) >= totalTasks)
        {
            hasCompletedAll = true;
        }

        if (!hasCompletedAll)
        {
            return RedirectToAction("Index");
        }

        ViewData["StudentName"] = studentName;
        ViewData["GradeSection"] = gradeSection;
        ViewData["TotalTaskCount"] = totalTasks;
        ViewData["CompletedDate"] = DateTime.Now.ToString("dd.MM.yyyy");
        return View();
    }

    [HttpGet("/Akademi/Gorev/{slug}")]
    [HttpGet("/Academy/Task/{slug}")]
    public IActionResult Task(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug)
            || int.TryParse(slug, out _)
            || !System.Text.RegularExpressions.Regex.IsMatch(slug, @"^[a-z0-9-]+$"))
        {
            return RedirectToAction("Index");
        }

        if (Request?.Query != null && (
            Request.Query.ContainsKey("id") ||
            Request.Query.ContainsKey("taskId") ||
            Request.Query.ContainsKey("gorev")))
        {
            return RedirectToAction("Index");
        }

        var task = _curriculumService.GetTaskBySlug(slug);
        if (task == null)
        {
            return RedirectToAction("Index");
        }

        if (!IsTaskUnlockedForCurrentVisitor(task.Id))
        {
            return RedirectToAction("Index");
        }

        string expVersion = ResolveExperimentVersionForCurrentVisitor();
        ViewData["TotalTaskCount"] = _curriculumService.GetTotalTaskCount();
        ViewData["ExperimentVersion"] = expVersion;
        if (_configuration != null)
        {
            ViewData["LessonVideo"] = LessonVideoCatalog.GetVideoForTask(_configuration, expVersion, task.Id);
        }
        return View(task);
    }

    private string ResolveExperimentVersionForCurrentVisitor()
    {
        int? activeStudentId = _cookieAccessor?.ReadSignedStudentId(Request);
        if (activeStudentId.HasValue && _studentService != null)
        {
            var state = _studentService.GetStudentState(activeStudentId.Value);
            if (state != null && !string.IsNullOrWhiteSpace(state.ExperimentVersion))
            {
                return state.ExperimentVersion;
            }
        }

        string? cookieVer = Request?.Cookies[StudentJoinController.VersionCookieName];
        return string.Equals(cookieVer, "V2", StringComparison.OrdinalIgnoreCase) ? "V2" : "V1";
    }

    public sealed class CompleteTaskRequest
    {
        public int TaskId { get; set; }
    }

    [EnableRateLimiting("telemetry")]
    [IgnoreAntiforgeryToken]
    [HttpPost("/api/academy/complete")]
    public IActionResult CompleteTask([FromBody] CompleteTaskRequest? req)
    {
        int totalTasks = _curriculumService.GetTotalTaskCount();
        if (req == null || req.TaskId < 1 || req.TaskId > totalTasks)
        {
            return BadRequest(new { ok = false });
        }

        int? activeStudentId = _cookieAccessor?.ReadSignedStudentId(Request);
        if (activeStudentId.HasValue && _studentService != null)
        {
            if (!_studentService.IsTaskUnlockedForStudent(activeStudentId.Value, req.TaskId))
            {
                return StatusCode(403, new { ok = false });
            }
            var state = _studentService.GetStudentState(activeStudentId.Value);
            if (state != null && !state.CompletedTaskIds.Contains(req.TaskId))
            {
                _studentService.RecordTelemetry(activeStudentId.Value, new ProjectA.Services.DTOs.TelemetryEventDto
                {
                    TaskId = req.TaskId,
                    EventType = "complete",
                    ElapsedSeconds = 0
                });
            }
            return Ok(new { ok = true, maxUnlocked = Math.Min(totalTasks, req.TaskId + 1) });
        }

        int currentMaxCompleted = _cookieAccessor?.ReadSignedGuestMaxCompleted(Request) ?? 0;
        if (req.TaskId > currentMaxCompleted + 1)
        {
            return StatusCode(403, new { ok = false });
        }

        int updatedMax = Math.Max(currentMaxCompleted, req.TaskId);
        if (_cookieAccessor != null && HttpContext != null)
        {
            _cookieAccessor.WriteSignedGuestMaxCompleted(HttpContext, updatedMax);
        }
        return Ok(new { ok = true, maxUnlocked = Math.Min(totalTasks, updatedMax + 1) });
    }

    private bool IsTaskUnlockedForCurrentVisitor(int taskId)
    {
        if (taskId <= 1) return true;
        if (User?.Identity?.IsAuthenticated == true && User.IsInRole("Admin")) return true;

        int? activeStudentId = _cookieAccessor?.ReadSignedStudentId(Request);
        if (activeStudentId.HasValue && _studentService != null)
        {
            return _studentService.IsTaskUnlockedForStudent(activeStudentId.Value, taskId);
        }

        int guestMaxCompleted = _cookieAccessor?.ReadSignedGuestMaxCompleted(Request) ?? 0;
        return taskId <= guestMaxCompleted + 1;
    }

    private int GetMaxUnlockedTaskIdForCurrentVisitor()
    {
        int total = _curriculumService.GetTotalTaskCount();
        if (User?.Identity?.IsAuthenticated == true && User.IsInRole("Admin")) return total;

        int? activeStudentId = _cookieAccessor?.ReadSignedStudentId(Request);
        if (activeStudentId.HasValue && _studentService != null)
        {
            return _studentService.GetMaxUnlockedTaskId(activeStudentId.Value);
        }

        return Math.Min(total, (_cookieAccessor?.ReadSignedGuestMaxCompleted(Request) ?? 0) + 1);
    }
}
