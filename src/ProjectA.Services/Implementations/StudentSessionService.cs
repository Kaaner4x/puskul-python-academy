using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ProjectA.Data.Repositories.Abstractions;
using ProjectA.Domain.Entities;
using ProjectA.Services.Abstractions;
using ProjectA.Services.DTOs;

namespace ProjectA.Services.Implementations;

public sealed partial class StudentSessionService : IStudentSessionService
{
    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly StringComparer TurkishIgnoreCaseComparer = StringComparer.Create(TurkishCulture, ignoreCase: true);

    public const string DefaultResearchJoinCode = "PSK-TEST";
    public static readonly string[] AllowedFieldAreas =
    [
        "Genel Yetenek",
        "Resim",
        "Müzik",
        "Genel Yetenek + Müzik",
        "Genel Yetenek + Resim"
    ];

    private readonly IClassroomRepository _classrooms;
    private readonly IStudentRepository _students;
    private readonly IStudentProgressRepository _progress;
    private readonly ITeacherRepository? _teachers;
    private readonly IPythonTaskRepository? _tasks;

    public StudentSessionService(
        IClassroomRepository classrooms,
        IStudentRepository students,
        IStudentProgressRepository progress,
        ITeacherRepository? teachers = null,
        IPythonTaskRepository? tasks = null)
    {
        _classrooms = classrooms;
        _students = students;
        _progress = progress;
        _teachers = teachers;
        _tasks = tasks;
    }

    private int GetTotalTaskCount() => _tasks?.GetTotalTaskCount() ?? 6;

    public static string NormalizeExperimentVersion(string? rawVersion)
    {
        if (string.IsNullOrWhiteSpace(rawVersion)) return "V1";
        string cleaned = rawVersion.Trim().ToUpperInvariant();
        return cleaned is "V2" or "2" ? "V2" : "V1";
    }

    public ServiceResult<StudentJoinResultDto> StartResearchSession(
        string? fullName,
        string gradeSection,
        string fieldArea,
        string? customGrade = null,
        string? customFieldArea = null,
        string? experimentVersion = null)
    {
        fullName = (fullName ?? string.Empty).Trim();
        gradeSection = (gradeSection ?? string.Empty).Trim();
        fieldArea = (fieldArea ?? string.Empty).Trim();
        customGrade = (customGrade ?? string.Empty).Trim();
        customFieldArea = (customFieldArea ?? string.Empty).Trim();
        string normalizedVersion = NormalizeExperimentVersion(experimentVersion);

        string? normalizedGrade = ResolveGradeSelection(gradeSection, customGrade);
        if (normalizedGrade == null)
            return ServiceResult<StudentJoinResultDto>.Fail("Lütfen sınıfını seç veya geçerli bir sınıf yaz (ör. 4. Sınıf, 9. Sınıf).");

        string? normalizedField = ResolveFieldSelection(fieldArea, customFieldArea);
        if (normalizedField == null)
            return ServiceResult<StudentJoinResultDto>.Fail("Lütfen alanını seç veya geçerli bir alan adı yaz (2–40 karakter).");

        bool isAnonymous = string.IsNullOrWhiteSpace(fullName);
        if (!isAnonymous && !UsernameRegex().IsMatch(fullName))
            return ServiceResult<StudentJoinResultDto>.Fail("Ad soyad 2–40 karakter olmalı ve yalnızca harf, rakam, boşluk, alt çizgi (_), tire (-) veya nokta (.) içermelidir.");

        var classroom = EnsureDefaultResearchClassroom();
        if (classroom == null)
            return ServiceResult<StudentJoinResultDto>.Fail("Test grubu hazırlanırken bir sorun oluştu.");

        var now = DateTime.UtcNow;
        Student student;
        bool isReturning = false;

        if (!isAnonymous)
        {
            var existing = _students.FindInClassroom(classroom.Id, fullName, normalizedGrade);
            if (existing != null)
            {
                _students.TouchLastActive(existing.Id, now);
                student = existing;
                isReturning = true;
            }
            else
            {
                try
                {
                    student = _students.Create(new Student
                    {
                        ClassroomId = classroom.Id,
                        FullName = fullName,
                        GradeSection = normalizedGrade,
                        FieldArea = normalizedField,
                        ExperimentVersion = normalizedVersion,
                        PinHash = string.Empty,
                        CreatedAtUtc = now,
                        LastActiveAtUtc = now
                    });
                }
                catch (Exception)
                {
                    // Concurrent double-submit race: resume the row inserted by the parallel request.
                    var raced = _students.FindInClassroom(classroom.Id, fullName, normalizedGrade);
                    if (raced == null) throw;
                    _students.TouchLastActive(raced.Id, now);
                    student = raced;
                    isReturning = true;
                }
            }
        }
        else
        {
            string anonName = GenerateUniqueAnonymousName(classroom.Id, normalizedGrade);
            student = _students.Create(new Student
            {
                ClassroomId = classroom.Id,
                FullName = anonName,
                GradeSection = normalizedGrade,
                FieldArea = normalizedField,
                ExperimentVersion = normalizedVersion,
                PinHash = string.Empty,
                CreatedAtUtc = now,
                LastActiveAtUtc = now
            });
        }

        var completedIds = _progress.GetByStudentId(student.Id)
            .Where(s => s.IsCompleted)
            .Select(s => s.TaskId)
            .OrderBy(id => id)
            .ToList();

        return ServiceResult<StudentJoinResultDto>.Ok(BuildDto(student, classroom, completedIds, isReturning));
    }

    public ServiceResult<StudentJoinResultDto> JoinOrResume(string joinCode, string fullName, string gradeSection)
    {
        joinCode = (joinCode ?? string.Empty).Trim().ToUpperInvariant();
        fullName = (fullName ?? string.Empty).Trim();
        gradeSection = (gradeSection ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(joinCode))
            return ServiceResult<StudentJoinResultDto>.Fail("Lütfen sınıf kodunu gir.");

        if (!UsernameRegex().IsMatch(fullName))
            return ServiceResult<StudentJoinResultDto>.Fail("Kullanıcı adı 2–40 karakter olmalı ve yalnızca harf, rakam, boşluk, alt çizgi (_), tire (-) veya nokta (.) içermelidir.");

        string? normalizedGrade = NormalizeGradeLevel(gradeSection);
        if (normalizedGrade == null)
            return ServiceResult<StudentJoinResultDto>.Fail("Lütfen 1. Sınıf ile 12. Sınıf arasında bir sınıf seç.");
        gradeSection = normalizedGrade;

        var classroom = _classrooms.GetByJoinCode(joinCode);
        if (classroom == null || !classroom.IsActive)
            return ServiceResult<StudentJoinResultDto>.Fail("Bu sınıf kodu bulunamadı. Kodunu kontrol edip tekrar dene!");

        var now = DateTime.UtcNow;
        var existing = _students.FindInClassroom(classroom.Id, fullName, gradeSection);
        bool isReturning = existing != null;
        Student student;

        if (existing != null)
        {
            _students.TouchLastActive(existing.Id, now);
            student = existing;
        }
        else
        {
            if (!classroom.IsJoinOpen)
                return ServiceResult<StudentJoinResultDto>.Fail("Bu sınıf şu an yeni öğrenci katılımına kapalı.");

            student = _students.Create(new Student
            {
                ClassroomId = classroom.Id,
                FullName = fullName,
                GradeSection = gradeSection,
                FieldArea = "Diğer",
                PinHash = string.Empty,
                CreatedAtUtc = now,
                LastActiveAtUtc = now
            });
        }

        var completedIds = _progress.GetByStudentId(student.Id)
            .Where(s => s.IsCompleted)
            .Select(s => s.TaskId)
            .OrderBy(id => id)
            .ToList();

        return ServiceResult<StudentJoinResultDto>.Ok(BuildDto(student, classroom, completedIds, isReturning));
    }

    public StudentJoinResultDto? GetStudentState(int studentId)
    {
        var student = _students.GetById(studentId);
        if (student == null) return null;

        var classroom = _classrooms.GetById(student.ClassroomId);
        if (classroom == null || !classroom.IsActive) return null;

        var completedIds = _progress.GetByStudentId(student.Id)
            .Where(s => s.IsCompleted)
            .Select(s => s.TaskId)
            .OrderBy(id => id)
            .ToList();

        return BuildDto(student, classroom, completedIds, isReturning: true);
    }

    public int GetMaxUnlockedTaskId(int studentId)
    {
        int total = GetTotalTaskCount();
        var student = _students.GetById(studentId);
        if (student == null) return 1;

        var classroom = _classrooms.GetById(student.ClassroomId);
        if (classroom == null || !classroom.IsActive) return 1;

        var completedIds = _progress.GetByStudentId(studentId)
            .Where(s => s.IsCompleted)
            .Select(s => s.TaskId)
            .ToHashSet();

        for (int id = 1; id <= total; id++)
        {
            if (!completedIds.Contains(id))
                return id;
        }
        return total;
    }

    public bool IsTaskUnlockedForStudent(int studentId, int taskId)
    {
        if (taskId < 1 || taskId > GetTotalTaskCount()) return false;
        var student = _students.GetById(studentId);
        if (student == null) return taskId == 1;

        var classroom = _classrooms.GetById(student.ClassroomId);
        if (classroom == null || !classroom.IsActive) return false;

        if (taskId == 1) return true;

        var completedIds = _progress.GetByStudentId(studentId)
            .Where(s => s.IsCompleted)
            .Select(s => s.TaskId)
            .ToHashSet();

        for (int prev = 1; prev < taskId; prev++)
        {
            if (!completedIds.Contains(prev)) return false;
        }
        return true;
    }

    public bool RecordTelemetry(int studentId, TelemetryEventDto telemetry)
    {
        if (telemetry == null || telemetry.TaskId < 1 || telemetry.TaskId > GetTotalTaskCount()) return false;

        var student = _students.GetById(studentId);
        if (student == null) return false;

        var classroom = _classrooms.GetById(student.ClassroomId);
        if (classroom == null || !classroom.IsActive) return false;

        var now = DateTime.UtcNow;
        bool isVideoWatch = string.Equals(telemetry.EventType, "video_watch", StringComparison.OrdinalIgnoreCase);
        bool isVideoSkip = string.Equals(telemetry.EventType, "video_skip", StringComparison.OrdinalIgnoreCase);
        bool isCompleted = string.Equals(telemetry.EventType, "complete", StringComparison.OrdinalIgnoreCase);
        int syntaxErr = string.Equals(telemetry.EventType, "syntax_error", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        int logicErr = string.Equals(telemetry.EventType, "logic_error", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        int hint = string.Equals(telemetry.EventType, "hint", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        int attempt = (isCompleted || syntaxErr > 0 || logicErr > 0 || string.Equals(telemetry.EventType, "attempt", StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
        int clampedSec = Math.Clamp(telemetry.ElapsedSeconds, 0, 1800);
        int taskSec = (isVideoWatch || isVideoSkip) ? 0 : clampedSec;
        int videoSec = (isVideoWatch || isVideoSkip) ? clampedSec : 0;
        int videoSkip = isVideoSkip ? 1 : 0;

        _progress.RecordEvent(
            studentId,
            telemetry.TaskId,
            isCompleted,
            attempt,
            syntaxErr,
            logicErr,
            hint,
            taskSec,
            now,
            videoSec,
            videoSkip);

        return true;
    }

    private Classroom? EnsureDefaultResearchClassroom()
    {
        var existing = _classrooms.GetByJoinCode(DefaultResearchJoinCode);
        if (existing != null) return existing;

        if (_teachers == null) return null;

        var admin = _teachers.GetFirstAdmin();
        if (admin == null)
        {
            string envAdmin = (Environment.GetEnvironmentVariable("ADMIN_USERNAME") ?? "admin").Trim().ToLowerInvariant();
            string envAdminEmail = envAdmin.Contains('@') ? envAdmin : $"{envAdmin}@puskul.local";
            admin = _teachers.GetByEmail(envAdminEmail)
                ?? _teachers.GetByEmail("admin@puskul.local")
                ?? _teachers.GetByEmail("test@puskul.edu.tr");
        }
        if (admin == null)
        {
            admin = _teachers.Create(new Teacher
            {
                FullName = "Admin",
                Email = "admin@puskul.local",
                PasswordHash = string.Empty,
                EmailVerified = true,
                Role = "Admin",
                RequireLoginCode = false,
                SecurityStamp = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        return _classrooms.Create(new Classroom
        {
            TeacherId = admin.Id,
            Name = "5–8. Sınıf Araştırma Grubu",
            JoinCode = DefaultResearchJoinCode,
            MaxUnlockedChapter = 3,
            IsActive = true,
            IsJoinOpen = true,
            CreatedAtUtc = DateTime.UtcNow
        });
    }

    private static StudentJoinResultDto BuildDto(Student student, Classroom classroom, List<int> completedIds, bool isReturning) => new()
    {
        StudentId = student.Id,
        ClassroomId = classroom.Id,
        ClassroomName = classroom.Name,
        JoinCode = classroom.JoinCode,
        FullName = student.FullName,
        GradeSection = student.GradeSection,
        FieldArea = student.FieldArea,
        ExperimentVersion = string.IsNullOrWhiteSpace(student.ExperimentVersion) ? "V1" : student.ExperimentVersion,
        MaxUnlockedChapter = classroom.MaxUnlockedChapter,
        CompletedTaskIds = completedIds,
        IsReturningStudent = isReturning,
        AnnouncementText = classroom.AnnouncementText,
        TargetStartTask = classroom.TargetStartTask,
        TargetEndTask = classroom.TargetEndTask,
        TargetDueDateUtc = classroom.TargetDueDateUtc,
        ShowLeaderboard = classroom.ShowLeaderboard
    };

    private string GenerateUniqueAnonymousName(int classroomId, string normalizedGrade)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            string candidate = $"Katılımcı-{RandomNumberGenerator.GetInt32(1000, 9999)}";
            if (_students.FindInClassroom(classroomId, candidate, normalizedGrade) == null)
                return candidate;
        }
        return $"Katılımcı-{RandomNumberGenerator.GetInt32(100000, 999999)}";
    }

    private static string CollapseSpaces(string value) =>
        MultiSpaceRegex().Replace((value ?? string.Empty).Trim(), " ");

    private static string? ResolveGradeSelection(string rawGrade, string customGrade)
    {
        string candidate = string.Equals(rawGrade, "__other__", StringComparison.OrdinalIgnoreCase)
            ? CollapseSpaces(customGrade)
            : CollapseSpaces(rawGrade);

        if (string.IsNullOrWhiteSpace(candidate)) return null;

        var compactGradeMatch = CompactGradeRegex().Match(candidate);
        if (compactGradeMatch.Success &&
            int.TryParse(compactGradeMatch.Groups[1].Value, out int matchedGrade) &&
            matchedGrade >= 1 && matchedGrade <= 12)
        {
            return $"{matchedGrade}. Sınıf";
        }

        var standard = NormalizeResearchGradeLevel(candidate);
        if (standard != null) return standard;

        if (int.TryParse(candidate, out int directNum) && directNum >= 1 && directNum <= 12)
            return $"{directNum}. Sınıf";

        return SafeLabelRegex().IsMatch(candidate) ? candidate : null;
    }

    private static string? ResolveFieldSelection(string rawField, string customField)
    {
        string candidate = string.Equals(rawField, "__other__", StringComparison.OrdinalIgnoreCase)
            ? CollapseSpaces(customField)
            : CollapseSpaces(rawField);

        if (string.IsNullOrWhiteSpace(candidate)) return null;

        foreach (var allowed in AllowedFieldAreas)
        {
            if (TurkishIgnoreCaseComparer.Equals(candidate, allowed))
                return allowed;
        }

        return SafeLabelRegex().IsMatch(candidate) ? candidate : null;
    }

    private static string? NormalizeResearchGradeLevel(string rawGrade)
    {
        if (string.IsNullOrWhiteSpace(rawGrade)) return null;
        string trimmed = rawGrade.Trim();

        if (int.TryParse(trimmed, out int numeric) && numeric >= 5 && numeric <= 8)
            return $"{numeric}. Sınıf";

        for (int g = 5; g <= 8; g++)
        {
            string expected = $"{g}. Sınıf";
            if (string.Equals(trimmed, expected, StringComparison.OrdinalIgnoreCase))
                return expected;
        }
        return null;
    }

    private static string? NormalizeGradeLevel(string rawGrade)
    {
        if (string.IsNullOrWhiteSpace(rawGrade)) return null;
        string trimmed = rawGrade.Trim();

        if (int.TryParse(trimmed, out int numeric) && numeric >= 1 && numeric <= 12)
            return $"{numeric}. Sınıf";

        for (int g = 1; g <= 12; g++)
        {
            string expected = $"{g}. Sınıf";
            if (string.Equals(trimmed, expected, StringComparison.OrdinalIgnoreCase))
                return expected;
        }
        return null;
    }

    [GeneratedRegex(@"^[a-zA-Z0-9çğıöşüÇĞİÖŞÜ _.\-]{2,40}$", RegexOptions.CultureInvariant)]
    private static partial Regex UsernameRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9çğıöşüÇĞİÖŞÜ _.\-+/]{2,40}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeLabelRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"^(\d{1,2})\s*\.?\s*s[ıiİI]n[ıiİI]f$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CompactGradeRegex();
}
