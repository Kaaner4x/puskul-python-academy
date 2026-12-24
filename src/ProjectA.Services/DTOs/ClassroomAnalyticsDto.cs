using ProjectA.Domain.Entities;

namespace ProjectA.Services.DTOs;

public sealed record ServiceResult<T>(bool Success, T? Data, string? ErrorMessage)
{
    public static ServiceResult<T> Ok(T data) => new(true, data, null);
    public static ServiceResult<T> Fail(string error) => new(false, default, error);
}

public sealed class StudentJoinResultDto
{
    public int StudentId { get; init; }
    public int ClassroomId { get; init; }
    public string ClassroomName { get; init; } = string.Empty;
    public string JoinCode { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string GradeSection { get; init; } = string.Empty;
    public string FieldArea { get; init; } = string.Empty;
    public string ExperimentVersion { get; init; } = "V1";
    public int MaxUnlockedChapter { get; init; } = 3;
    public IReadOnlyList<int> CompletedTaskIds { get; init; } = Array.Empty<int>();
    public bool IsReturningStudent { get; init; }
    public string AnnouncementText { get; init; } = string.Empty;
    public int TargetStartTask { get; init; } = 1;
    public int TargetEndTask { get; init; } = 0;
    public DateTime? TargetDueDateUtc { get; init; }
    public bool ShowLeaderboard { get; init; }
}

public sealed class TelemetryEventDto
{
    public int TaskId { get; set; }
    public string EventType { get; set; } = string.Empty; // complete | syntax_error | logic_error | hint | attempt
    public int ElapsedSeconds { get; set; }
}

public sealed class StudentSummaryDto
{
    public int StudentId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string GradeSection { get; init; } = string.Empty;
    public int CompletedCount { get; init; }
    public int TotalTasks { get; init; } = 6;
    public int ProgressPercent => TotalTasks > 0 ? (int)Math.Round(CompletedCount * 100.0 / TotalTasks) : 0;
    public int Chapter1Completed { get; init; }
    public int Chapter2Completed { get; init; }
    public int Chapter3Completed { get; init; }
    public int TotalAttempts { get; init; }
    public int TotalSyntaxErrors { get; init; }
    public int TotalLogicErrors { get; init; }
    public int TotalHints { get; init; }
    public int TotalTimeSeconds { get; init; }
    public DateTime LastActiveAtUtc { get; init; }
    public string CertificateLevel { get; init; } = string.Empty;
    public bool NeedsAttention { get; init; }
    public string AttentionReason { get; init; } = string.Empty;
    public bool IsOnlineNow { get; init; }
    public int LastTaskId { get; init; }
    public bool TargetCompleted { get; init; }
    public int TargetDoneCount { get; init; }
    public int TargetTotalCount { get; init; }
    public IReadOnlyDictionary<int, string> TaskStatusMap { get; init; } = new Dictionary<int, string>();
    public IReadOnlyList<StudentTaskStat> TaskStats { get; init; } = Array.Empty<StudentTaskStat>();
}

public sealed class StrugglingTaskDto
{
    public int TaskId { get; init; }
    public string TaskTitle { get; init; } = string.Empty;
    public int ChapterId { get; init; }
    public int TotalErrors { get; init; }
    public int TotalHints { get; init; }
    public int AttemptCount { get; init; }
    public int StudentCount { get; init; }
}

public sealed class ClassroomDetailDto
{
    public Classroom Classroom { get; init; } = new();
    public string TeacherName { get; init; } = string.Empty;
    public int StudentCount { get; init; }
    public double AverageProgressPercent { get; init; }
    public int TotalCompletedTasks { get; init; }
    public int TotalTimeMinutes { get; init; }
    public IReadOnlyList<StudentSummaryDto> Students { get; init; } = Array.Empty<StudentSummaryDto>();
    public IReadOnlyList<StrugglingTaskDto> TopStrugglingTasks { get; init; } = Array.Empty<StrugglingTaskDto>();
    public IReadOnlyList<StudentSummaryDto> StudentsNeedingAttention { get; init; } = Array.Empty<StudentSummaryDto>();
    public ChapterComparisonDto ChapterComparison { get; init; } = new();
    public ClassroomBadgesDto Badges { get; init; } = new();
    public int OnlineStudentCount { get; init; }
    public int TargetCompletedStudentCount { get; init; }
}

public sealed class CertificateDto
{
    public string StudentName { get; init; } = string.Empty;
    public string GradeSection { get; init; } = string.Empty;
    public string ClassroomName { get; init; } = string.Empty;
    public string TeacherName { get; init; } = string.Empty;
    public string AchievementTitle { get; init; } = string.Empty;
    public int CompletedCount { get; init; }
    public int TotalTasks { get; init; } = 6;
    public DateTime IssuedAtUtc { get; init; } = DateTime.UtcNow;
}
