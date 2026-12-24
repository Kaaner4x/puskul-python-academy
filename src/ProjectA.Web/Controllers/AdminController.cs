using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ProjectA.Services.Abstractions;
using ProjectA.Web.Configuration;

namespace ProjectA.Web.Controllers;

public sealed class AdminController : Controller
{
    private readonly ITeacherAuthService _authService;
    private readonly IResearchAnalyticsService _researchService;
    private readonly IExcelExportService _excelService;
    private readonly ILogger<AdminController> _logger;

    public AdminController(
        ITeacherAuthService authService,
        IResearchAnalyticsService researchService,
        IExcelExportService excelService,
        ILogger<AdminController> logger)
    {
        _authService = authService;
        _researchService = researchService;
        _excelService = excelService;
        _logger = logger;
    }

    [HttpGet("/Admin")]
    [HttpGet("/Admin/Giris")]
    [HttpGet("/yonetim/giris")]
    public IActionResult Login()
    {
        if (User.Identity?.IsAuthenticated == true && User.IsInRole("Admin"))
            return RedirectToAction(nameof(Dashboard));
        return View();
    }

    [EnableRateLimiting("auth")]
    [HttpPost("/Admin/Giris")]
    public async Task<IActionResult> Login(string username, string password, string? website = null)
    {
        if (!string.IsNullOrEmpty(website))
        {
            _logger.LogWarning("Admin login honeypot triggered from {RemoteIp}", HttpContext.Connection.RemoteIpAddress);
            ViewData["Error"] = "Giriş doğrulanamadı.";
            return View();
        }

        string raw = (username ?? string.Empty).Trim().ToLowerInvariant();
        string rawPassword = password ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 120 || rawPassword.Length < 6 || rawPassword.Length > 128)
        {
            ViewData["Error"] = "Kullanıcı adı veya şifre hatalı.";
            ViewData["Username"] = username;
            return View();
        }

        string lookupEmail = raw.Contains('@') ? raw : $"{raw}@puskul.local";

        var auth = _authService.Authenticate(lookupEmail, rawPassword, out _);
        if (!auth.Success || auth.Data == null || !string.Equals(auth.Data.Role, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Failed admin login attempt for {Username}", raw);
            bool isLockout = auth.ErrorMessage?.Contains("dakika", StringComparison.OrdinalIgnoreCase) == true;
            ViewData["Error"] = isLockout ? auth.ErrorMessage : "Kullanıcı adı veya şifre hatalı.";
            ViewData["Username"] = username;
            return View();
        }

        await CookieSignInHelper.SignInAsync(HttpContext, auth.Data);
        _logger.LogInformation("Admin {Email} signed in successfully", auth.Data.Email);
        return RedirectToAction(nameof(Dashboard));
    }

    [Authorize]
    [HttpPost("/Admin/Cikis")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [Authorize(Roles = "Admin")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    [HttpGet("/Admin/Panel")]
    [HttpGet("/yonetim/panel")]
    public IActionResult Dashboard()
    {
        var dashboard = _researchService.BuildResearchDashboard();
        ViewData["AdminName"] = User.Identity?.Name ?? "Admin";
        return View(dashboard);
    }

    [Authorize(Roles = "Admin")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    [HttpGet("/Admin/Ogrenci/{studentId:int}")]
    public IActionResult StudentDetail(int studentId)
    {
        var detail = _researchService.BuildStudentComparativeDetail(studentId);
        if (detail == null) return RedirectToAction(nameof(Dashboard));
        return View(detail);
    }

    [Authorize(Roles = "Admin")]
    [HttpGet("/Admin/ExportExcel")]
    public IActionResult ExportExcel([FromQuery] int anon = 0)
    {
        bool anonymize = anon == 1;
        var dashboard = _researchService.BuildResearchDashboard();
        byte[] bytes = _excelService.ExportResearchWorkbook(dashboard, anonymize);
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmm");
        string prefix = anonymize ? "puskul-istatistik-anonim" : "puskul-istatistik";
        _logger.LogInformation("Admin {Admin} exported research Excel workbook (anonymized={Anonymized}, {StudentCount} students)", User.Identity?.Name, anonymize, dashboard.Students.Count);
        return File(
            bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"{prefix}-{stamp}.xlsx");
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("/Admin/Ogrenci/{studentId:int}/Sifirla")]
    public IActionResult ResetStudentProgress(int studentId)
    {
        bool ok = _researchService.ResetStudentProgress(studentId);
        _logger.LogInformation("Admin {Admin} reset progress for student {StudentId}: {Success}", User.Identity?.Name, studentId, ok);
        TempData[ok ? "AdminSuccess" : "AdminError"] = ok
            ? "Öğrencinin görev ilerlemesi sıfırlandı."
            : "İlerleme sıfırlanamadı.";
        return RedirectToAction(nameof(Dashboard));
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("/Admin/Ogrenci/{studentId:int}/Sil")]
    public IActionResult DeleteStudent(int studentId)
    {
        bool ok = _researchService.DeleteStudent(studentId);
        _logger.LogInformation("Admin {Admin} deleted student {StudentId}: {Success}", User.Identity?.Name, studentId, ok);
        TempData[ok ? "AdminSuccess" : "AdminError"] = ok
            ? "Öğrenci kaydı silindi."
            : "Öğrenci silinemedi.";
        return RedirectToAction(nameof(Dashboard));
    }
}
