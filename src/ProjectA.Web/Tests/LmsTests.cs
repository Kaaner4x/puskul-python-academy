using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using ProjectA.Data.Repositories.InMemory;
using ProjectA.Data.Repositories.Sqlite;
using ProjectA.Data.Sqlite;
using ProjectA.Services.DTOs;
using ProjectA.Services.Implementations;

namespace ProjectA.Web.Tests;

public static class LmsTests
{
    public static void Run(Action<bool, string> assert)
    {
        string tempDbPath = Path.Combine(Path.GetTempPath(), $"puskul-lms-test-{Guid.NewGuid():N}.db");
        try
        {
            var factory = new SqliteConnectionFactory(tempDbPath);
            factory.EnsureDatabaseInitialized();

            var teacherRepo = new SqliteTeacherRepository(factory);
            var classroomRepo = new SqliteClassroomRepository(factory);
            var studentRepo = new SqliteStudentRepository(factory);
            var progressRepo = new SqliteStudentProgressRepository(factory);
            var taskRepo = new InMemoryPythonTaskRepository();

            var authService = new TeacherAuthService(teacherRepo);
            var classroomService = new ClassroomService(classroomRepo, studentRepo, progressRepo);
            var studentService = new StudentSessionService(classroomRepo, studentRepo, progressRepo, teacherRepo);
            var analyticsService = new ClassroomAnalyticsService(classroomRepo, teacherRepo, studentRepo, progressRepo, taskRepo);
            var researchService = new ResearchAnalyticsService(studentRepo, progressRepo, taskRepo);
            var excelService = new ExcelExportService();
            var exportService = new ReportExportService();

            // 1. Teacher Registration, 6-Digit Email Verification, Login 2FA & Account Security
            var reg1 = authService.RegisterAsync("Ayşe Yılmaz", "ayse@okul.edu.tr", "GucluSifre123").GetAwaiter().GetResult();
            assert(reg1.Success && reg1.Data != null && reg1.Data.Teacher.Id > 0 && !string.IsNullOrEmpty(reg1.Data.DevVerificationCode), "LMS: Teacher registration succeeds and generates 6-digit verification code");

            var authBeforeVerify = authService.Authenticate("ayse@okul.edu.tr", "GucluSifre123", out bool needsVerify);
            assert(!authBeforeVerify.Success && needsVerify, "LMS: Unverified teacher is blocked from login until email is verified");

            var verifyWrong = authService.VerifyEmail("ayse@okul.edu.tr", "000000");
            assert(!verifyWrong.Success, "LMS: Wrong 6-digit verification code is rejected");

            var verifyOk = authService.VerifyEmail("ayse@okul.edu.tr", reg1.Data!.DevVerificationCode!);
            assert(verifyOk.Success && verifyOk.Data != null && verifyOk.Data.EmailVerified, "LMS: Valid 6-digit verification code marks teacher email verified");

            var regDup = authService.RegisterAsync("Başka Öğretmen", "AYSE@okul.edu.tr", "Sifre456").GetAwaiter().GetResult();
            assert(!regDup.Success, "LMS: Duplicate verified teacher email is rejected (case-insensitive)");

            // Prototype default: Login 2FA is OFF by default (direct single-step login)
            var loginDirectDefault = authService.BeginLoginAsync("ayse@okul.edu.tr", "GucluSifre123").GetAwaiter().GetResult();
            assert(loginDirectDefault.Success && loginDirectDefault.Data != null && !loginDirectDefault.Data.RequiresLoginCode && loginDirectDefault.Data.Teacher.LastLoginAtUtc.HasValue, "Prototype Auth: Verified teacher logs in directly without mandatory 2FA");
            assert(loginDirectDefault.Data!.Teacher.Role == "Teacher", "Security: Newly registered teacher receives Teacher role (not Admin)");

            // Opt-in Login 2FA still works if explicitly enabled with current password
            assert(!authService.ToggleRequireLoginCode(reg1.Data.Teacher.Id, "YanlisSifre", true).Success, "Security: Enabling 2FA requires valid current password");
            assert(authService.ToggleRequireLoginCode(reg1.Data.Teacher.Id, "GucluSifre123", true).Success, "Security: Teacher can opt-in to 2FA with valid current password");
            var login2Fa = authService.BeginLoginAsync("ayse@okul.edu.tr", "GucluSifre123").GetAwaiter().GetResult();
            assert(login2Fa.Success && login2Fa.Data != null && login2Fa.Data.RequiresLoginCode && !string.IsNullOrEmpty(login2Fa.Data.DevCode), "Security: Opted-in teacher login requires 6-digit 2FA code");
            assert(!authService.VerifyLoginCode("ayse@okul.edu.tr", "000000").Success, "Security: Wrong 2FA login code is rejected");
            var login2FaOk = authService.VerifyLoginCode("ayse@okul.edu.tr", login2Fa.Data!.DevCode!);
            assert(login2FaOk.Success && login2FaOk.Data != null && login2FaOk.Data.LastLoginAtUtc.HasValue, "Security: Valid 2FA login code completes login and updates LastLoginAtUtc");
            assert(authService.ToggleRequireLoginCode(reg1.Data.Teacher.Id, "GucluSifre123", false).Success, "Security: Teacher can disable 2FA with valid current password");

            // Admin role seeding & password rotation sync + Brute-force account lockout
            var seededAdmin = authService.EnsureVerifiedTeacher("Admin", "admin@puskul.local", "AdminPass123", requireLoginCode: false, role: "Admin", syncPasswordAndRole: true);
            assert(seededAdmin.Role == "Admin", "Security: Seeded admin receives Admin role");
            var rotatedAdmin = authService.EnsureVerifiedTeacher("Admin", "admin@puskul.local", "RotatedPass456", requireLoginCode: false, role: "Admin", syncPasswordAndRole: true);
            assert(!authService.Authenticate("admin@puskul.local", "AdminPass123", out _).Success, "Security: Old admin password rejected after rotation");
            assert(authService.Authenticate("admin@puskul.local", "RotatedPass456", out _).Success, "Security: New admin password accepted after rotation");

            for (int f = 0; f < 5; f++)
            {
                authService.Authenticate("lockout-test@puskul.local", "WrongPass", out _);
            }
            var lockedRes = authService.Authenticate("lockout-test@puskul.local", "WrongPass", out _);
            assert(!lockedRes.Success && (lockedRes.ErrorMessage?.Contains("dakika", StringComparison.OrdinalIgnoreCase) ?? false), "Security: 5 consecutive failed logins trigger temporary lockout");

            // Profile update
            var profRes = authService.UpdateProfile(reg1.Data.Teacher.Id, "Ayşe Yılmaz Öğretmen");
            assert(profRes.Success && profRes.Data?.FullName == "Ayşe Yılmaz Öğretmen", "LMS: Teacher can update FullName");

            // Password change rotates SecurityStamp
            string stampBeforePwd = authService.GetById(reg1.Data.Teacher.Id)!.SecurityStamp;
            assert(!authService.ChangePassword(reg1.Data.Teacher.Id, "YanlisSifre", "YeniSifre456").Success, "Security: ChangePassword rejects wrong current password");
            var pwdRes = authService.ChangePassword(reg1.Data.Teacher.Id, "GucluSifre123", "YeniSifre456");
            assert(pwdRes.Success && pwdRes.Data != null && pwdRes.Data.SecurityStamp != stampBeforePwd, "Security: ChangePassword rotates SecurityStamp");

            // 2-step email change keeps old email until verified
            assert(!authService.RequestEmailChangeAsync(reg1.Data.Teacher.Id, "YanlisSifre", "yeni@okul.edu.tr").GetAwaiter().GetResult().Success, "Security: RequestEmailChange rejects wrong current password");
            var emailReq = authService.RequestEmailChangeAsync(reg1.Data.Teacher.Id, "YeniSifre456", "ayse.yeni@okul.edu.tr").GetAwaiter().GetResult();
            assert(emailReq.Success && emailReq.Data != null && !string.IsNullOrEmpty(emailReq.Data.DevVerificationCode), "Security: 2-step email change sends code to new email");
            assert(authService.GetById(reg1.Data.Teacher.Id)!.Email == "ayse@okul.edu.tr", "Security: Email remains unchanged until 6-digit code is confirmed");
            assert(!authService.ConfirmEmailChange(reg1.Data.Teacher.Id, "000000").Success, "Security: Wrong email-change code is rejected");
            var emailConf = authService.ConfirmEmailChange(reg1.Data.Teacher.Id, emailReq.Data!.DevVerificationCode!);
            assert(emailConf.Success && emailConf.Data?.Email == "ayse.yeni@okul.edu.tr", "Security: ConfirmEmailChange updates email and rotates stamp");

            // Password reset flow
            var resetUnknown = authService.RequestPasswordResetAsync("yok@okul.edu.tr").GetAwaiter().GetResult();
            assert(resetUnknown.Success && resetUnknown.Data == null, "Security: Password reset does not leak unknown email");
            var resetReq = authService.RequestPasswordResetAsync("ayse.yeni@okul.edu.tr").GetAwaiter().GetResult();
            assert(resetReq.Success && resetReq.Data != null && !string.IsNullOrEmpty(resetReq.Data.DevVerificationCode), "Security: Password reset generates 6-digit code");
            string stampBeforeReset = authService.GetById(reg1.Data.Teacher.Id)!.SecurityStamp;
            assert(!authService.CompletePasswordReset("ayse.yeni@okul.edu.tr", "000000", "SifirSifre99").Success, "Security: Wrong password reset code rejected");
            assert(authService.CompletePasswordReset("ayse.yeni@okul.edu.tr", resetReq.Data!.DevVerificationCode!, "SifirSifre99").Success, "Security: Valid password reset updates password");
            assert(authService.GetById(reg1.Data.Teacher.Id)!.SecurityStamp != stampBeforeReset, "Security: Password reset rotates SecurityStamp");

            // Sign out all devices rotates SecurityStamp
            string stampBeforeSignOut = authService.GetById(reg1.Data.Teacher.Id)!.SecurityStamp;
            var signOutAll = authService.SignOutAllDevices(reg1.Data.Teacher.Id);
            assert(signOutAll.Success && signOutAll.Data != stampBeforeSignOut, "Security: SignOutAllDevices rotates SecurityStamp");

            var authOk = authService.Authenticate("ayse.yeni@okul.edu.tr", "SifirSifre99", out bool needsVerifyAfter);
            assert(authOk.Success && !needsVerifyAfter && authOk.Data?.Id == reg1.Data.Teacher.Id, "LMS: Verified teacher authentication succeeds with reset password");

            var authFail = authService.Authenticate("ayse.yeni@okul.edu.tr", "YanlisSifre", out _);
            assert(!authFail.Success, "LMS: Teacher authentication rejects invalid password");

            var reg2 = authService.RegisterAsync("Mehmet Demir", "mehmet@okul.edu.tr", "Sifre789").GetAwaiter().GetResult();
            assert(reg2.Success && reg2.Data != null, "LMS: Second teacher registration succeeds");
            assert(authService.VerifyEmail("mehmet@okul.edu.tr", reg2.Data!.DevVerificationCode!).Success, "LMS: Second teacher email verified");

            int teacher1Id = reg1.Data.Teacher.Id;
            int teacher2Id = reg2.Data.Teacher.Id;

            // 2. Classroom Creation, Pacing & Ownership Isolation
            var clsRes = classroomService.CreateClassroom(teacher1Id, "5-A Python Kodlama", maxUnlockedChapter: 2);
            assert(clsRes.Success && clsRes.Data != null, "LMS: Classroom creation succeeds");
            var classroom = clsRes.Data!;
            assert(classroom.JoinCode.StartsWith("PSK-", StringComparison.Ordinal) && classroom.JoinCode.Length == 8, "LMS: JoinCode follows PSK-XXXX format");
            assert(classroom.MaxUnlockedChapter == 2, "LMS: Initial MaxUnlockedChapter persisted");

            assert(classroomService.GetOwnedClassroom(classroom.Id, teacher2Id) == null, "LMS: Other teacher cannot access classroom");
            assert(!classroomService.UpdatePacing(classroom.Id, teacher2Id, 1), "LMS: Other teacher cannot update pacing");
            assert(classroomService.UpdatePacing(classroom.Id, teacher1Id, 1), "LMS: Owner can update pacing to Chapter 1");
            assert(classroomService.GetOwnedClassroom(classroom.Id, teacher1Id)?.MaxUnlockedChapter == 1, "LMS: Updated pacing persisted");

            // 3. Student Join & Resume (Minimum-info: JoinCode + Username whitelist + 1..12 grade, no PIN)
            var joinBad = studentService.JoinOrResume("PSK-0000", "ali_kodcu", "5. Sınıf");
            assert(!joinBad.Success, "LMS: Invalid classroom code rejected");

            var joinXss = studentService.JoinOrResume(classroom.JoinCode, "');alert(1);//", "5. Sınıf");
            assert(!joinXss.Success, "Security P0: XSS single-quote username rejected by whitelist");

            var joinBadGrade = studentService.JoinOrResume(classroom.JoinCode, "ali_kodcu", "13. Sınıf");
            assert(!joinBadGrade.Success, "LMS: Out-of-range grade level (13. Sınıf) rejected");

            var join1 = studentService.JoinOrResume(classroom.JoinCode, "ali_kodcu", "5. Sınıf");
            assert(join1.Success && join1.Data != null && !join1.Data.IsReturningStudent, "LMS: First student joins cleanly with minimum info");

            var joinResume = studentService.JoinOrResume(classroom.JoinCode.ToLowerInvariant(), "ALI_KODCU", "5");
            assert(joinResume.Success && joinResume.Data != null && joinResume.Data.IsReturningStudent && joinResume.Data.StudentId == join1.Data!.StudentId, "LMS: Returning student resumes same record");

            var join2 = studentService.JoinOrResume(classroom.JoinCode, "zeynep_py", "5. Sınıf");
            assert(join2.Success && join2.Data != null && join2.Data.StudentId != join1.Data!.StudentId, "LMS: Second student gets separate record");

            int aliId = join1.Data!.StudentId;
            int zeynepId = join2.Data!.StudentId;

            // 4. Telemetry Recording (6-task flow)
            assert(studentService.RecordTelemetry(aliId, new TelemetryEventDto { TaskId = 1, EventType = "syntax_error", ElapsedSeconds = 12 }), "LMS: Records syntax_error telemetry");
            assert(studentService.RecordTelemetry(aliId, new TelemetryEventDto { TaskId = 1, EventType = "hint", ElapsedSeconds = 5 }), "LMS: Records hint telemetry");
            assert(studentService.RecordTelemetry(aliId, new TelemetryEventDto { TaskId = 1, EventType = "complete", ElapsedSeconds = 20 }), "LMS: Records complete telemetry");
            assert(studentService.RecordTelemetry(aliId, new TelemetryEventDto { TaskId = 6, EventType = "complete", ElapsedSeconds = 30 }), "LMS: Records Task 6 complete telemetry");
            assert(!studentService.RecordTelemetry(aliId, new TelemetryEventDto { TaskId = 7, EventType = "complete", ElapsedSeconds = 5 }), "LMS: Rejects out-of-range TaskId > 6");

            // Zeynep struggles on Task 2 (triggers struggling task + needs attention: >= 8 errors)
            for (int i = 0; i < 8; i++)
            {
                studentService.RecordTelemetry(zeynepId, new TelemetryEventDto { TaskId = 2, EventType = "logic_error", ElapsedSeconds = 15 });
            }

            var aliState = studentService.GetStudentState(aliId);
            assert(aliState != null && aliState.CompletedTaskIds.Contains(1) && aliState.CompletedTaskIds.Contains(6), "LMS: Student state returns synced completed task IDs");

            // 5. Analytics, Smart Alerts & Certificate
            var report = analyticsService.BuildClassroomReport(classroom.Id, teacher1Id);
            assert(report != null, "LMS: Classroom analytics report builds cleanly");
            assert(report!.Students.Count == 2, "LMS: Report contains both students");
            assert(report.TotalCompletedTasks == 2, "LMS: Report reflects total completed tasks");

            var aliRow = report.Students.FirstOrDefault(s => s.StudentId == aliId);
            var zeynepRow = report.Students.FirstOrDefault(s => s.StudentId == zeynepId);
            assert(aliRow != null && aliRow.CompletedCount == 2 && aliRow.TotalTasks == 6 && aliRow.Chapter1Completed == 2, "LMS: Ali's 6-task progress breakdown is accurate");
            assert(aliRow != null && aliRow.TotalSyntaxErrors == 1 && aliRow.TotalHints == 1 && aliRow.TotalTimeSeconds == 67, "LMS: Ali's error/hint/time stats are accurate");
            assert(zeynepRow != null && zeynepRow.NeedsAttention, "LMS: Zeynep flagged as NeedsAttention after repeated errors");
            assert(report.TopStrugglingTasks.Any(t => t.TaskId == 2), "LMS: Task 2 appears in TopStrugglingTasks");

            var cert = analyticsService.BuildStudentCertificate(aliId, teacher1Id);
            assert(cert != null && cert.StudentName == "ali_kodcu" && cert.CompletedCount == 2 && cert.TotalTasks == 6, "LMS: Certificate builds for owned student");
            assert(analyticsService.BuildStudentCertificate(aliId, teacher2Id) == null, "LMS: Certificate denied for non-owner teacher");

            // 6. CSV (UTF-8 BOM + Formula Injection Protection) & JSON Exports
            byte[] csvBytes = exportService.ExportClassroomCsv(report);
            assert(csvBytes.Length > 3 && csvBytes[0] == 0xEF && csvBytes[1] == 0xBB && csvBytes[2] == 0xBF, "LMS: CSV export includes UTF-8 BOM for Excel Turkish support");
            string csvText = Encoding.UTF8.GetString(csvBytes, 3, csvBytes.Length - 3);
            assert(csvText.Contains("ali_kodcu") && csvText.Contains("zeynep_py"), "LMS: CSV export includes student rows");

            var formulaReport = new ClassroomDetailDto
            {
                Classroom = report.Classroom,
                Students = new[] { new StudentSummaryDto { FullName = "=1+1", GradeSection = "5. Sınıf" } }
            };
            byte[] formulaCsv = exportService.ExportClassroomCsv(formulaReport);
            string formulaCsvText = Encoding.UTF8.GetString(formulaCsv, 3, formulaCsv.Length - 3);
            assert(formulaCsvText.Contains("\"'=1+1\""), "Security P1: CSV export neutralizes leading '=' formula injection");

            var sqliteHealth = new ProjectA.Web.HealthChecks.SqliteHealthCheck(factory);
            var dbHealthRes = sqliteHealth.CheckHealthAsync(new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext()).GetAwaiter().GetResult();
            assert(dbHealthRes.Status == Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy, "Ops P1: SqliteHealthCheck reports Healthy");

            byte[] jsonBytes = exportService.ExportClassroomJson(report);
            string jsonText = Encoding.UTF8.GetString(jsonBytes);
            assert(jsonText.Contains("5-A Python Kodlama") && jsonText.Contains("ali_kodcu"), "LMS: JSON export includes classroom and student analytics");

            // 7. New Teacher Features: Settings, Announcement, Homework Target, Join Lock, Code Regeneration, Student Detail, Bulk Certs, Badges, Reset & Remove
            var setRes = classroomService.UpdateSettings(classroom.Id, teacher1Id, new ClassroomSettingsInputDto
            {
                AnnouncementText = "Bugün if girintisine dikkat!",
                TargetStartTask = 1,
                TargetEndTask = 1,
                TargetDueDate = "2026-12-31",
                IsJoinOpen = false,
                ShowLeaderboard = true
            });
            assert(setRes.Success, "LMS: Classroom settings (announcement, target, join lock, leaderboard) saved");

            var joinWhileClosed = studentService.JoinOrResume(classroom.JoinCode, "yeni_ogrenci", "5. Sınıf");
            assert(!joinWhileClosed.Success, "LMS: New student blocked when IsJoinOpen is false");
            var existingWhileClosed = studentService.JoinOrResume(classroom.JoinCode, "ali_kodcu", "5. Sınıf");
            assert(existingWhileClosed.Success && existingWhileClosed.Data!.AnnouncementText == "Bugün if girintisine dikkat!", "LMS: Existing student can resume when join is closed and receives announcement");

            var updatedReport = analyticsService.BuildClassroomReport(classroom.Id, teacher1Id)!;
            assert(updatedReport.TargetCompletedStudentCount == 1, "LMS: Target completion count accurate");
            assert(updatedReport.ChapterComparison.Chapter1AvgPercent > 0, "LMS: Chapter comparison averages computed");
            assert(updatedReport.Badges.ShowLeaderboard && updatedReport.Badges.Awards.Count > 0, "LMS: Positive badge awards generated");
            assert(updatedReport.Students.First(s => s.StudentId == aliId).TaskStatusMap[1] == "done", "LMS: Heatmap marks completed task as done");
            assert(updatedReport.Students.First(s => s.StudentId == zeynepId).TaskStatusMap[2] == "struggling", "LMS: Heatmap marks 3+ error task as struggling");

            var studentDetail = analyticsService.BuildStudentDetail(aliId, teacher1Id);
            assert(studentDetail != null && studentDetail.Tasks.Count == 6 && studentDetail.Tasks[0].IsCompleted, "LMS: StudentDetail returns all 6 tasks with progress");

            var bulkCerts = analyticsService.BuildBulkCertificates(classroom.Id, teacher1Id);
            assert(bulkCerts != null && bulkCerts.Count == 2, "LMS: BulkCertificates returns certificates for all students");

            string oldCode = classroom.JoinCode;
            var regen = classroomService.RegenerateJoinCode(classroom.Id, teacher1Id);
            assert(regen.Success && !string.IsNullOrEmpty(regen.Data) && regen.Data != oldCode, "LMS: JoinCode regenerates cleanly");

            // Teacher Rename Student (ownership + whitelist + collision check)
            assert(!classroomService.RenameStudent(classroom.Id, aliId, teacher2Id, "hacker_ali").Success, "Security: Non-owner teacher cannot rename student");
            assert(!classroomService.RenameStudent(classroom.Id, aliId, teacher1Id, "');alert(1)").Success, "Security: RenameStudent rejects XSS username");
            assert(!classroomService.RenameStudent(classroom.Id, aliId, teacher1Id, "zeynep_py").Success, "LMS: RenameStudent rejects colliding username in same grade");
            var renameOk = classroomService.RenameStudent(classroom.Id, aliId, teacher1Id, "ali_python");
            assert(renameOk.Success && studentService.GetStudentState(aliId)!.FullName == "ali_python", "LMS: Owner teacher can rename student cleanly");

            assert(classroomService.ResetStudentProgress(classroom.Id, aliId, teacher1Id), "LMS: ResetStudentProgress clears student progress");
            assert(studentService.GetStudentState(aliId)!.CompletedTaskIds.Count == 0, "LMS: Student has 0 completed tasks after reset");
            assert(classroomService.RemoveStudent(classroom.Id, zeynepId, teacher1Id), "LMS: RemoveStudent removes student from classroom");
            assert(analyticsService.BuildClassroomReport(classroom.Id, teacher1Id)!.StudentCount == 1, "LMS: Student count drops after removal");

            // 8. Classroom Deletion, KVKK Teacher Account Deletion & Static Assets Check
            assert(classroomService.DeleteClassroom(classroom.Id, teacher1Id), "LMS: Owner can delete classroom");
            assert(classroomService.GetOwnedClassroom(classroom.Id, teacher1Id) == null, "LMS: Deleted classroom is gone");

            assert(!authService.DeleteAccount(teacher2Id, "YanlisSifre").Success, "Security: DeleteAccount rejects wrong current password");
            assert(authService.DeleteAccount(teacher2Id, "Sifre789").Success, "KVKK: DeleteAccount permanently removes teacher account");
            assert(authService.GetById(teacher2Id) == null, "KVKK: Deleted teacher no longer exists");

            // 9. Code-Free Research Session (Optional Name, 5-8 + Custom Grade, BİLSEM Areas + Custom Field), 3-Way Comparative Analytics & Multi-Sheet .xlsx Excel Export
            assert(!studentService.StartResearchSession("Ali", "__other__", "Genel Yetenek", "", null).Success, "Research: Rejects empty custom grade");
            assert(!studentService.StartResearchSession("Ali", "6. Sınıf", "__other__", null, "');alert(1)").Success, "Research: Rejects unsafe custom FieldArea");

            var anonJoin = studentService.StartResearchSession("", "6. Sınıf", "Genel Yetenek");
            assert(anonJoin.Success && anonJoin.Data != null && anonJoin.Data.FullName.StartsWith("Katılımcı-") && anonJoin.Data.FieldArea == "Genel Yetenek", "Research: Anonymous student joins without name or join code");

            var namedJoin = studentService.StartResearchSession("Ece Kaya", "6. Sınıf", "Genel Yetenek + Müzik");
            assert(namedJoin.Success && namedJoin.Data != null && namedJoin.Data.FullName == "Ece Kaya" && namedJoin.Data.FieldArea == "Genel Yetenek + Müzik", "Research: Named student joins with BİLSEM area");

            var customJoin = studentService.StartResearchSession("Mert Demir", "__other__", "__other__", "  9.sınıf ", "  Robotik  ", "V2");
            assert(customJoin.Success && customJoin.Data != null && customJoin.Data.GradeSection == "9. Sınıf" && customJoin.Data.FieldArea == "Robotik" && customJoin.Data.ExperimentVersion == "V2", "Research: Student can enter custom grade, custom field, and V2 version cleanly");

            var turkishUpperJoin = studentService.StartResearchSession("İrem Yılmaz", "__other__", "__other__", "  9.SINIF ", "  MÜZİK  ");
            assert(turkishUpperJoin.Success && turkishUpperJoin.Data != null && turkishUpperJoin.Data.GradeSection == "9. Sınıf" && turkishUpperJoin.Data.FieldArea == "Müzik", "Research P2: Turkish uppercase custom grade/field (9.SINIF / MÜZİK) normalizes to canonical labels");
            researchService.DeleteStudent(turkishUpperJoin.Data!.StudentId);

            studentService.RecordTelemetry(namedJoin.Data!.StudentId, new TelemetryEventDto { TaskId = 1, EventType = "complete", ElapsedSeconds = 25 });
            studentService.RecordTelemetry(namedJoin.Data.StudentId, new TelemetryEventDto { TaskId = 2, EventType = "complete", ElapsedSeconds = 40 });
            studentService.RecordTelemetry(customJoin.Data!.StudentId, new TelemetryEventDto { TaskId = 1, EventType = "complete", ElapsedSeconds = 18 });

            var dash = researchService.BuildResearchDashboard();
            assert(dash.TotalTasks == 6 && dash.Overall.StudentCount == 3, "Research: Dashboard aggregates all students across grades");
            assert(dash.VersionGroups.Count == 2 && dash.VersionGroups[0].StudentCount == 2 && dash.VersionGroups[1].StudentCount == 1, "Research: Dashboard computes V1 vs V2 comparison groups");
            assert(dash.GradeGroups.Count == 5 && dash.FieldGroups.Count == 6 && dash.TaskMetrics.Count == 6, "Research: Standard + custom grade/field groups and 6-task comparisons computed");
            assert(dash.Overall.MedianProgressPercent == 16.7 && dash.Overall.StdDevProgressPercent > 0 && dash.Overall.AvgLearningProgressPercent > 0,
                "Research P2: Dashboard computes SD, Median, Learning (G1-4), and Evaluation (G5-6) statistics");

            var eceDetail = researchService.BuildStudentComparativeDetail(namedJoin.Data.StudentId);
            assert(eceDetail != null && eceDetail.Summary.CompletedCount == 2 && eceDetail.Summary.LearningProgressPercent == 50.0 && eceDetail.GradeGroup.StudentCount == 2 && eceDetail.OverallGroup.StudentCount == 3 && eceDetail.Tasks.Count == 6, "Research: 3-way student comparative detail (self vs grade vs overall) is accurate");

            byte[] xlsxBytes = excelService.ExportResearchWorkbook(dash);
            assert(xlsxBytes.Length > 500 && xlsxBytes[0] == (byte)'P' && xlsxBytes[1] == (byte)'K', "Research: Excel export produces valid OpenXML .xlsx ZIP workbook");
            using (var msFull = new MemoryStream(xlsxBytes))
            using (var zipFull = new System.IO.Compression.ZipArchive(msFull, System.IO.Compression.ZipArchiveMode.Read))
            {
                bool all6Sheets = Enumerable.Range(1, 6).All(i => zipFull.GetEntry($"xl/worksheets/sheet{i}.xml") != null);
                assert(all6Sheets, "Research P2: Excel workbook contains all 6 worksheets (sheet1..sheet6)");
            }

            byte[] anonXlsx = excelService.ExportResearchWorkbook(dash, anonymize: true);
            using (var msAnon = new MemoryStream(anonXlsx))
            using (var zipAnon = new System.IO.Compression.ZipArchive(msAnon, System.IO.Compression.ZipArchiveMode.Read))
            {
                using var r1 = new StreamReader(zipAnon.GetEntry("xl/worksheets/sheet1.xml")!.Open());
                string anonSheet1 = r1.ReadToEnd();
                using var r6 = new StreamReader(zipAnon.GetEntry("xl/worksheets/sheet6.xml")!.Open());
                string anonSheet6 = r6.ReadToEnd();
                assert(anonSheet1.Contains("Katılımcı #001", StringComparison.Ordinal) && !anonSheet1.Contains("Ece Kaya", StringComparison.Ordinal)
                    && anonSheet6.Contains("Katılımcı #001", StringComparison.Ordinal) && !anonSheet6.Contains("Ece Kaya", StringComparison.Ordinal),
                    "KVKK P2: Anonymous Excel export masks student real names with Katılımcı #001 across sheet1 and sheet6");
            }

            // 9b. OTP 5-attempt lockout on VerifyEmail, ConfirmEmailChange, CompletePasswordReset
            var otpReg = authService.RegisterAsync("OTP Test", "otp-lock@puskul.edu.tr", "Sifre123").GetAwaiter().GetResult();
            assert(otpReg.Success && otpReg.Data != null, "Security P2: OTP lockout test teacher registered");
            string validVerifyCode = otpReg.Data!.DevVerificationCode!;
            string wrongVerifyCode = validVerifyCode == "000001" ? "000002" : "000001";
            for (int i = 0; i < 5; i++) authService.VerifyEmail("otp-lock@puskul.edu.tr", wrongVerifyCode);
            assert(!authService.VerifyEmail("otp-lock@puskul.edu.tr", validVerifyCode).Success, "Security P2: 5 wrong VerifyEmail attempts invalidate the OTP code");

            var resendVerify = authService.ResendVerificationCodeAsync("otp-lock@puskul.edu.tr").GetAwaiter().GetResult();
            assert(authService.VerifyEmail("otp-lock@puskul.edu.tr", resendVerify.Data!.DevVerificationCode!).Success, "Security P2: Resent VerifyEmail code succeeds after lockout");

            var otpTeacher = teacherRepo.GetByEmail("otp-lock@puskul.edu.tr")!;
            var emailChgReq = authService.RequestEmailChangeAsync(otpTeacher.Id, "Sifre123", "otp-lock-new@puskul.edu.tr").GetAwaiter().GetResult();
            string validEmailChgCode = emailChgReq.Data!.DevVerificationCode!;
            string wrongEmailChgCode = validEmailChgCode == "000001" ? "000002" : "000001";
            for (int i = 0; i < 5; i++) authService.ConfirmEmailChange(otpTeacher.Id, wrongEmailChgCode);
            assert(!authService.ConfirmEmailChange(otpTeacher.Id, validEmailChgCode).Success, "Security P2: 5 wrong ConfirmEmailChange attempts invalidate the OTP code");

            var resetReqOtp = authService.RequestPasswordResetAsync("otp-lock@puskul.edu.tr").GetAwaiter().GetResult();
            string validResetCode = resetReqOtp.Data!.DevVerificationCode!;
            string wrongResetCode = validResetCode == "000001" ? "000002" : "000001";
            for (int i = 0; i < 5; i++) authService.CompletePasswordReset("otp-lock@puskul.edu.tr", wrongResetCode, "YeniSifre99");
            assert(!authService.CompletePasswordReset("otp-lock@puskul.edu.tr", validResetCode, "YeniSifre99").Success, "Security P2: 5 wrong CompletePasswordReset attempts invalidate the OTP code");

            var formulaDash = new ResearchDashboardDto
            {
                TotalTasks = 10,
                Students =
                [
                    new StudentComparativeSummaryDto
                    {
                        StudentId = 99,
                        FullName = " +1+1",
                        GradeSection = "\t=CMD()",
                        FieldArea = "Genel Yetenek"
                    }
                ]
            };
            byte[] formulaXlsx = excelService.ExportResearchWorkbook(formulaDash);
            using (var ms = new MemoryStream(formulaXlsx))
            using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read))
            {
                var sheet1 = zip.GetEntry("xl/worksheets/sheet1.xml");
                assert(sheet1 != null, "Security P1: Excel workbook contains sheet1.xml");
                using var reader = new StreamReader(sheet1!.Open());
                string xml = reader.ReadToEnd();
                assert(xml.Contains("&apos; +1+1", StringComparison.Ordinal) && xml.Contains("&apos;\t=CMD()", StringComparison.Ordinal),
                    "Security P1: Excel export neutralizes leading-whitespace and control-char formula injection");
            }

            string cwd = Directory.GetCurrentDirectory();
            string root = Directory.Exists(Path.Combine(cwd, "Views"))
                ? cwd
                : Path.Combine(cwd, "src", "ProjectA.Web");
            assert(!Directory.Exists(Path.Combine(root, "Views", "Teacher")), "Legacy Views/Teacher removed (Admin + Student only)");
            assert(File.Exists(Path.Combine(root, "Views", "Admin", "Login.cshtml")), "Admin: Views/Admin/Login.cshtml exists");
            assert(File.Exists(Path.Combine(root, "Views", "Admin", "Dashboard.cshtml")), "Admin: Views/Admin/Dashboard.cshtml exists");
            assert(File.Exists(Path.Combine(root, "Views", "Admin", "StudentDetail.cshtml")), "Admin: Views/Admin/StudentDetail.cshtml exists");
            assert(File.Exists(Path.Combine(root, "Views", "StudentJoin", "Index.cshtml")), "Student: Views/StudentJoin/Index.cshtml exists");
            assert(File.Exists(Path.Combine(root, "wwwroot", "css", "teacher-panel.css")), "Admin: wwwroot/css/teacher-panel.css exists");
            assert(File.Exists(Path.Combine(root, "wwwroot", "js", "teacher-actions.js")), "Security P0: wwwroot/js/teacher-actions.js exists");
            assert(File.Exists(Path.Combine(root, "wwwroot", "js", "student-telemetry.js")), "Student: wwwroot/js/student-telemetry.js exists");
            string adminRazor = File.ReadAllText(Path.Combine(root, "Views", "Admin", "Dashboard.cshtml"));
            assert(!adminRazor.Contains("onsubmit=\"return confirm("), "Security P0: Admin/Dashboard.cshtml has zero inline onsubmit confirm XSS vectors");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TryDelete(tempDbPath);
            TryDelete(tempDbPath + "-wal");
            TryDelete(tempDbPath + "-shm");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Ignore temp cleanup race
        }
    }
}
