namespace ProjectA.Services.DTOs;

public sealed class GroupComparisonDto
{
    public string GroupName { get; init; } = string.Empty;
    public int StudentCount { get; init; }
    public double AvgCompletedTasks { get; init; }
    public double AvgProgressPercent { get; init; }
    public double StdDevProgressPercent { get; init; }
    public double MedianProgressPercent { get; init; }
    public double AvgLearningProgressPercent { get; init; }
    public double AvgTransferProgressPercent { get; init; }
    public double AvgAttempts { get; init; }
    public double AvgSyntaxErrors { get; init; }
    public double AvgLogicErrors { get; init; }
    public double AvgHints { get; init; }
    public double AvgTimeSeconds { get; init; }
    public double AvgVideoWatchSeconds { get; init; }
    public double AvgVideoSkips { get; init; }
    public double V1CompletionRatePercent { get; init; }
    public double V2CompletionRatePercent { get; init; }
    public double V1AvgAttempts { get; init; }
    public double V2AvgAttempts { get; init; }
    public double V1AvgErrors { get; init; }
    public double V2AvgErrors { get; init; }
    public double V1AvgTimeSeconds { get; init; }
    public double V2AvgTimeSeconds { get; init; }
}

public sealed class ResearchTaskMetricDto
{
    public int TaskId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Concept { get; init; } = string.Empty;
    public int CompletedStudents { get; init; }
    public double CompletionRatePercent { get; init; }
    public double AvgAttempts { get; init; }
    public double AvgErrors { get; init; }
    public double AvgHints { get; init; }
    public double AvgTimeSeconds { get; init; }
    public double AvgVideoWatchSeconds { get; init; }
    public double AvgVideoSkips { get; init; }
    public double V1CompletionRatePercent { get; init; }
    public double V2CompletionRatePercent { get; init; }
    public double V1AvgAttempts { get; init; }
    public double V2AvgAttempts { get; init; }
    public double V1AvgErrors { get; init; }
    public double V2AvgErrors { get; init; }
    public double V1AvgTimeSeconds { get; init; }
    public double V2AvgTimeSeconds { get; init; }
}

public sealed class StudentComparativeSummaryDto
{
    public int StudentId { get; init; }
    public int ClassroomId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string GradeSection { get; init; } = string.Empty;
    public string FieldArea { get; init; } = string.Empty;
    public string ExperimentVersion { get; init; } = "V1";
    public int CompletedCount { get; init; }
    public int TotalTasks { get; init; } = 6;
    public double ProgressPercent { get; init; }
    public double LearningProgressPercent { get; init; }
    public double TransferProgressPercent { get; init; }
    public int TotalAttempts { get; init; }
    public int TotalSyntaxErrors { get; init; }
    public int TotalLogicErrors { get; init; }
    public int TotalHints { get; init; }
    public int TotalTimeSeconds { get; init; }
    public int TotalVideoWatchSeconds { get; init; }
    public int TotalVideoSkips { get; init; }
    public bool IsOnlineNow { get; init; }
    public DateTime LastActiveAtUtc { get; init; }
    public double GradeGroupAvgPercent { get; init; }
    public double DeltaVsGradePercent { get; init; }
    public double OverallAvgPercent { get; init; }
    public double DeltaVsOverallPercent { get; init; }
    public double FieldGroupAvgPercent { get; init; }
    public Dictionary<int, string> TaskStatusMap { get; init; } = new();
}

public sealed class StudentTaskComparativeRowDto
{
    public int TaskId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Concept { get; init; } = string.Empty;
    public bool IsCompleted { get; init; }
    public string StatusCode { get; init; } = "none";
    public int AttemptCount { get; init; }
    public int SyntaxErrorCount { get; init; }
    public int LogicErrorCount { get; init; }
    public int HintCount { get; init; }
    public int TimeSpentSeconds { get; init; }
    public double GradeAvgAttempts { get; init; }
    public double GradeAvgTimeSeconds { get; init; }
    public double OverallAvgAttempts { get; init; }
    public double OverallAvgTimeSeconds { get; init; }
}

public sealed class StudentComparativeDetailDto
{
    public StudentComparativeSummaryDto Summary { get; init; } = new();
    public GroupComparisonDto GradeGroup { get; init; } = new();
    public GroupComparisonDto FieldGroup { get; init; } = new();
    public GroupComparisonDto OverallGroup { get; init; } = new();
    public IReadOnlyList<StudentTaskComparativeRowDto> Tasks { get; init; } = Array.Empty<StudentTaskComparativeRowDto>();
}

public sealed class ResearchDashboardDto
{
    public int TotalTasks { get; init; } = 6;
    public GroupComparisonDto Overall { get; init; } = new();
    public int OnlineStudentCount { get; init; }
    public IReadOnlyList<GroupComparisonDto> VersionGroups { get; init; } = Array.Empty<GroupComparisonDto>();
    public IReadOnlyList<GroupComparisonDto> GradeGroups { get; init; } = Array.Empty<GroupComparisonDto>();
    public IReadOnlyList<GroupComparisonDto> FieldGroups { get; init; } = Array.Empty<GroupComparisonDto>();
    public IReadOnlyList<ResearchTaskMetricDto> TaskMetrics { get; init; } = Array.Empty<ResearchTaskMetricDto>();
    public IReadOnlyList<StudentComparativeSummaryDto> Students { get; init; } = Array.Empty<StudentComparativeSummaryDto>();
    public IReadOnlyDictionary<int, IReadOnlyList<StudentTaskComparativeRowDto>> StudentTaskRows { get; init; } =
        new Dictionary<int, IReadOnlyList<StudentTaskComparativeRowDto>>();
}
