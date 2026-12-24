using System.Globalization;
using ProjectA.Data.Repositories.Abstractions;
using ProjectA.Domain.Entities;
using ProjectA.Services.Abstractions;
using ProjectA.Services.DTOs;

namespace ProjectA.Services.Implementations;

public sealed class ResearchAnalyticsService : IResearchAnalyticsService
{
    private static readonly StringComparer TurkishIgnoreCase = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);

    private static readonly string[] OrderedGrades = ["5. Sınıf", "6. Sınıf", "7. Sınıf", "8. Sınıf"];
    private static readonly string[] OrderedFields =
    [
        "Genel Yetenek",
        "Resim",
        "Müzik",
        "Genel Yetenek + Müzik",
        "Genel Yetenek + Resim"
    ];

    private readonly IStudentRepository _students;
    private readonly IStudentProgressRepository _progress;
    private readonly IPythonTaskRepository _tasks;

    public ResearchAnalyticsService(
        IStudentRepository students,
        IStudentProgressRepository progress,
        IPythonTaskRepository tasks)
    {
        _students = students;
        _progress = progress;
        _tasks = tasks;
    }

    public ResearchDashboardDto BuildResearchDashboard()
    {
        var allTasks = _tasks.GetAllTasks();
        int totalTasks = Math.Max(1, allTasks.Count);
        var allStudents = _students.GetAll();
        var allStats = _progress.GetAll();

        var statsByStudent = allStats
            .GroupBy(s => s.StudentId)
            .ToDictionary(g => g.Key, g => g.ToDictionary(x => x.TaskId));

        var now = DateTime.UtcNow;
        var rawSummaries = new List<RawStudentMetrics>(allStudents.Count);

        foreach (var st in allStudents)
        {
            statsByStudent.TryGetValue(st.Id, out var taskMap);
            taskMap ??= new Dictionary<int, StudentTaskStat>();

            int completed = 0, learningCompleted = 0, transferCompleted = 0;
            int attempts = 0, synErr = 0, logErr = 0, hints = 0, timeSec = 0, videoWatchSec = 0, videoSkips = 0;
            var statusMap = new Dictionary<int, string>(totalTasks);

            foreach (var task in allTasks)
            {
                if (taskMap.TryGetValue(task.Id, out var stat))
                {
                    if (stat.IsCompleted)
                    {
                        completed++;
                        if (task.ChapterId <= 1) learningCompleted++;
                        else transferCompleted++;
                    }
                    attempts += stat.AttemptCount;
                    synErr += stat.SyntaxErrorCount;
                    logErr += stat.LogicErrorCount;
                    hints += stat.HintCount;
                    timeSec += stat.TimeSpentSeconds;
                    videoWatchSec += stat.VideoWatchSeconds;
                    videoSkips += stat.VideoSkipCount;

                    statusMap[task.Id] = ResolveStatus(stat);
                }
                else
                {
                    statusMap[task.Id] = "none";
                }
            }

            int learningTotal = Math.Max(1, allTasks.Count(t => t.ChapterId <= 1));
            int transferTotal = Math.Max(1, allTasks.Count(t => t.ChapterId > 1));

            rawSummaries.Add(new RawStudentMetrics
            {
                Student = st,
                Completed = completed,
                ProgressPercent = Math.Round(completed * 100.0 / totalTasks, 1),
                LearningProgressPercent = Math.Round(learningCompleted * 100.0 / learningTotal, 1),
                TransferProgressPercent = Math.Round(transferCompleted * 100.0 / transferTotal, 1),
                Attempts = attempts,
                SyntaxErrors = synErr,
                LogicErrors = logErr,
                Hints = hints,
                TimeSeconds = timeSec,
                VideoWatchSeconds = videoWatchSec,
                VideoSkips = videoSkips,
                IsOnline = (now - st.LastActiveAtUtc).TotalMinutes <= 5,
                TaskMap = taskMap,
                StatusMap = statusMap
            });
        }

        var overallGroup = AggregateGroup("Tüm Öğrenciler (5–8)", rawSummaries);

        var versionGroups = new List<GroupComparisonDto>
        {
            AggregateGroup("V1 (Parçalı Video)", rawSummaries.Where(r => !string.Equals(r.Student.ExperimentVersion, "V2", StringComparison.OrdinalIgnoreCase)).ToList()),
            AggregateGroup("V2 (Tek Video)", rawSummaries.Where(r => string.Equals(r.Student.ExperimentVersion, "V2", StringComparison.OrdinalIgnoreCase)).ToList())
        };

        var allGradeNames = OrderedGrades
            .Concat(rawSummaries.Select(r => r.Student.GradeSection).Where(g => !string.IsNullOrWhiteSpace(g)))
            .Distinct(TurkishIgnoreCase)
            .ToList();

        var allFieldNames = OrderedFields
            .Concat(rawSummaries.Select(r => r.Student.FieldArea).Where(f => !string.IsNullOrWhiteSpace(f)))
            .Distinct(TurkishIgnoreCase)
            .ToList();

        var gradeGroups = allGradeNames
            .Select(g => AggregateGroup(g, rawSummaries.Where(r => TurkishIgnoreCase.Equals(r.Student.GradeSection, g)).ToList()))
            .ToList();

        var fieldGroups = allFieldNames
            .Select(f => AggregateGroup(f, rawSummaries.Where(r => TurkishIgnoreCase.Equals(r.Student.FieldArea, f)).ToList()))
            .ToList();

        var gradeLookup = gradeGroups.ToDictionary(g => g.GroupName, TurkishIgnoreCase);
        var fieldLookup = fieldGroups.ToDictionary(f => f.GroupName, TurkishIgnoreCase);

        var taskMetrics = new List<ResearchTaskMetricDto>(allTasks.Count);
        var overallTaskAvgAttempts = new Dictionary<int, double>();
        var overallTaskAvgTime = new Dictionary<int, double>();
        var gradeTaskAvgAttempts = new Dictionary<(string Grade, int TaskId), double>();
        var gradeTaskAvgTime = new Dictionary<(string Grade, int TaskId), double>();

        var v1Raw = rawSummaries.Where(r => !string.Equals(r.Student.ExperimentVersion, "V2", StringComparison.OrdinalIgnoreCase)).ToList();
        var v2Raw = rawSummaries.Where(r => string.Equals(r.Student.ExperimentVersion, "V2", StringComparison.OrdinalIgnoreCase)).ToList();

        foreach (var task in allTasks)
        {
            var touched = rawSummaries
                .Select(r => r.TaskMap.TryGetValue(task.Id, out var s) ? s : null)
                .Where(s => s != null)
                .ToList();

            var v1Touched = v1Raw
                .Select(r => r.TaskMap.TryGetValue(task.Id, out var s) ? s : null)
                .Where(s => s != null)
                .ToList();

            var v2Touched = v2Raw
                .Select(r => r.TaskMap.TryGetValue(task.Id, out var s) ? s : null)
                .Where(s => s != null)
                .ToList();

            int compCount = touched.Count(s => s!.IsCompleted);
            double compPct = rawSummaries.Count > 0 ? Math.Round(compCount * 100.0 / rawSummaries.Count, 1) : 0;
            double avgAtt = touched.Count > 0 ? Math.Round(touched.Average(s => s!.AttemptCount), 1) : 0;
            double avgErr = touched.Count > 0 ? Math.Round(touched.Average(s => s!.SyntaxErrorCount + s.LogicErrorCount), 1) : 0;
            double avgHint = touched.Count > 0 ? Math.Round(touched.Average(s => s!.HintCount), 1) : 0;
            double avgTime = touched.Count > 0 ? Math.Round(touched.Average(s => s!.TimeSpentSeconds), 1) : 0;
            double avgVidWatch = touched.Count > 0 ? Math.Round(touched.Average(s => s!.VideoWatchSeconds), 1) : 0;
            double avgVidSkips = touched.Count > 0 ? Math.Round(touched.Average(s => s!.VideoSkipCount), 1) : 0;

            double v1CompPct = v1Raw.Count > 0 ? Math.Round(v1Touched.Count(s => s!.IsCompleted) * 100.0 / v1Raw.Count, 1) : 0;
            double v2CompPct = v2Raw.Count > 0 ? Math.Round(v2Touched.Count(s => s!.IsCompleted) * 100.0 / v2Raw.Count, 1) : 0;
            double v1AvgAtt = v1Touched.Count > 0 ? Math.Round(v1Touched.Average(s => s!.AttemptCount), 1) : 0;
            double v2AvgAtt = v2Touched.Count > 0 ? Math.Round(v2Touched.Average(s => s!.AttemptCount), 1) : 0;
            double v1AvgErr = v1Touched.Count > 0 ? Math.Round(v1Touched.Average(s => s!.SyntaxErrorCount + s.LogicErrorCount), 1) : 0;
            double v2AvgErr = v2Touched.Count > 0 ? Math.Round(v2Touched.Average(s => s!.SyntaxErrorCount + s.LogicErrorCount), 1) : 0;
            double v1AvgTime = v1Touched.Count > 0 ? Math.Round(v1Touched.Average(s => s!.TimeSpentSeconds), 1) : 0;
            double v2AvgTime = v2Touched.Count > 0 ? Math.Round(v2Touched.Average(s => s!.TimeSpentSeconds), 1) : 0;

            overallTaskAvgAttempts[task.Id] = avgAtt;
            overallTaskAvgTime[task.Id] = avgTime;

            taskMetrics.Add(new ResearchTaskMetricDto
            {
                TaskId = task.Id,
                Title = task.Title,
                Concept = task.Concept,
                CompletedStudents = compCount,
                CompletionRatePercent = compPct,
                AvgAttempts = avgAtt,
                AvgErrors = avgErr,
                AvgHints = avgHint,
                AvgTimeSeconds = avgTime,
                AvgVideoWatchSeconds = avgVidWatch,
                AvgVideoSkips = avgVidSkips,
                V1CompletionRatePercent = v1CompPct,
                V2CompletionRatePercent = v2CompPct,
                V1AvgAttempts = v1AvgAtt,
                V2AvgAttempts = v2AvgAtt,
                V1AvgErrors = v1AvgErr,
                V2AvgErrors = v2AvgErr,
                V1AvgTimeSeconds = v1AvgTime,
                V2AvgTimeSeconds = v2AvgTime
            });

            foreach (var g in allGradeNames)
            {
                var gTouched = rawSummaries
                    .Where(r => TurkishIgnoreCase.Equals(r.Student.GradeSection, g))
                    .Select(r => r.TaskMap.TryGetValue(task.Id, out var s) ? s : null)
                    .Where(s => s != null)
                    .ToList();

                gradeTaskAvgAttempts[(g, task.Id)] = gTouched.Count > 0 ? Math.Round(gTouched.Average(s => s!.AttemptCount), 1) : 0;
                gradeTaskAvgTime[(g, task.Id)] = gTouched.Count > 0 ? Math.Round(gTouched.Average(s => s!.TimeSpentSeconds), 1) : 0;
            }
        }

        var studentSummaries = new List<StudentComparativeSummaryDto>(rawSummaries.Count);
        var studentTaskRows = new Dictionary<int, IReadOnlyList<StudentTaskComparativeRowDto>>(rawSummaries.Count);

        foreach (var r in rawSummaries)
        {
            double gradeAvg = gradeLookup.TryGetValue(r.Student.GradeSection, out var gg) ? gg.AvgProgressPercent : overallGroup.AvgProgressPercent;
            double fieldAvg = fieldLookup.TryGetValue(r.Student.FieldArea, out var fg) ? fg.AvgProgressPercent : overallGroup.AvgProgressPercent;

            studentSummaries.Add(new StudentComparativeSummaryDto
            {
                StudentId = r.Student.Id,
                ClassroomId = r.Student.ClassroomId,
                FullName = r.Student.FullName,
                GradeSection = r.Student.GradeSection,
                FieldArea = r.Student.FieldArea,
                ExperimentVersion = string.IsNullOrWhiteSpace(r.Student.ExperimentVersion) ? "V1" : r.Student.ExperimentVersion,
                CompletedCount = r.Completed,
                TotalTasks = totalTasks,
                ProgressPercent = r.ProgressPercent,
                LearningProgressPercent = r.LearningProgressPercent,
                TransferProgressPercent = r.TransferProgressPercent,
                TotalAttempts = r.Attempts,
                TotalSyntaxErrors = r.SyntaxErrors,
                TotalLogicErrors = r.LogicErrors,
                TotalHints = r.Hints,
                TotalTimeSeconds = r.TimeSeconds,
                TotalVideoWatchSeconds = r.VideoWatchSeconds,
                TotalVideoSkips = r.VideoSkips,
                IsOnlineNow = r.IsOnline,
                LastActiveAtUtc = r.Student.LastActiveAtUtc,
                GradeGroupAvgPercent = gradeAvg,
                DeltaVsGradePercent = Math.Round(r.ProgressPercent - gradeAvg, 1),
                OverallAvgPercent = overallGroup.AvgProgressPercent,
                DeltaVsOverallPercent = Math.Round(r.ProgressPercent - overallGroup.AvgProgressPercent, 1),
                FieldGroupAvgPercent = fieldAvg,
                TaskStatusMap = r.StatusMap
            });

            var rows = new List<StudentTaskComparativeRowDto>(allTasks.Count);
            foreach (var task in allTasks)
            {
                r.TaskMap.TryGetValue(task.Id, out var stat);
                gradeTaskAvgAttempts.TryGetValue((r.Student.GradeSection, task.Id), out double gAtt);
                gradeTaskAvgTime.TryGetValue((r.Student.GradeSection, task.Id), out double gTime);

                rows.Add(new StudentTaskComparativeRowDto
                {
                    TaskId = task.Id,
                    Title = task.Title,
                    Concept = task.Concept,
                    IsCompleted = stat?.IsCompleted ?? false,
                    StatusCode = stat != null ? ResolveStatus(stat) : "none",
                    AttemptCount = stat?.AttemptCount ?? 0,
                    SyntaxErrorCount = stat?.SyntaxErrorCount ?? 0,
                    LogicErrorCount = stat?.LogicErrorCount ?? 0,
                    HintCount = stat?.HintCount ?? 0,
                    TimeSpentSeconds = stat?.TimeSpentSeconds ?? 0,
                    GradeAvgAttempts = gAtt,
                    GradeAvgTimeSeconds = gTime,
                    OverallAvgAttempts = overallTaskAvgAttempts[task.Id],
                    OverallAvgTimeSeconds = overallTaskAvgTime[task.Id]
                });
            }
            studentTaskRows[r.Student.Id] = rows;
        }

        return new ResearchDashboardDto
        {
            TotalTasks = totalTasks,
            Overall = overallGroup,
            OnlineStudentCount = rawSummaries.Count(r => r.IsOnline),
            VersionGroups = versionGroups,
            GradeGroups = gradeGroups,
            FieldGroups = fieldGroups,
            TaskMetrics = taskMetrics,
            Students = studentSummaries,
            StudentTaskRows = studentTaskRows
        };
    }

    public StudentComparativeDetailDto? BuildStudentComparativeDetail(int studentId)
    {
        var dash = BuildResearchDashboard();
        var summary = dash.Students.FirstOrDefault(s => s.StudentId == studentId);
        if (summary == null) return null;

        var gradeGroup = dash.GradeGroups.FirstOrDefault(g => TurkishIgnoreCase.Equals(g.GroupName, summary.GradeSection))
            ?? new GroupComparisonDto { GroupName = summary.GradeSection };
        var fieldGroup = dash.FieldGroups.FirstOrDefault(f => TurkishIgnoreCase.Equals(f.GroupName, summary.FieldArea))
            ?? new GroupComparisonDto { GroupName = summary.FieldArea };
        var tasks = dash.StudentTaskRows.TryGetValue(studentId, out var rows)
            ? rows
            : Array.Empty<StudentTaskComparativeRowDto>();

        return new StudentComparativeDetailDto
        {
            Summary = summary,
            GradeGroup = gradeGroup,
            FieldGroup = fieldGroup,
            OverallGroup = dash.Overall,
            Tasks = tasks
        };
    }

    public bool DeleteStudent(int studentId)
    {
        var st = _students.GetById(studentId);
        if (st == null) return false;
        return _students.Delete(studentId, st.ClassroomId);
    }

    public bool ResetStudentProgress(int studentId)
    {
        var st = _students.GetById(studentId);
        if (st == null) return false;
        _progress.DeleteByStudentId(studentId);
        return true;
    }

    private static GroupComparisonDto AggregateGroup(string name, List<RawStudentMetrics> items)
    {
        if (items.Count == 0)
            return new GroupComparisonDto { GroupName = name };

        var progresses = items.Select(x => x.ProgressPercent).OrderBy(v => v).ToList();
        double mean = progresses.Average();
        double variance = progresses.Count > 1
            ? progresses.Sum(v => Math.Pow(v - mean, 2)) / (progresses.Count - 1)
            : 0.0;
        double stdDev = Math.Sqrt(variance);
        double median = progresses.Count % 2 == 1
            ? progresses[progresses.Count / 2]
            : (progresses[progresses.Count / 2 - 1] + progresses[progresses.Count / 2]) / 2.0;

        return new GroupComparisonDto
        {
            GroupName = name,
            StudentCount = items.Count,
            AvgCompletedTasks = Math.Round(items.Average(x => x.Completed), 2),
            AvgProgressPercent = Math.Round(mean, 1),
            StdDevProgressPercent = Math.Round(stdDev, 1),
            MedianProgressPercent = Math.Round(median, 1),
            AvgLearningProgressPercent = Math.Round(items.Average(x => x.LearningProgressPercent), 1),
            AvgTransferProgressPercent = Math.Round(items.Average(x => x.TransferProgressPercent), 1),
            AvgAttempts = Math.Round(items.Average(x => x.Attempts), 1),
            AvgSyntaxErrors = Math.Round(items.Average(x => x.SyntaxErrors), 1),
            AvgLogicErrors = Math.Round(items.Average(x => x.LogicErrors), 1),
            AvgHints = Math.Round(items.Average(x => x.Hints), 1),
            AvgTimeSeconds = Math.Round(items.Average(x => x.TimeSeconds), 1),
            AvgVideoWatchSeconds = Math.Round(items.Average(x => x.VideoWatchSeconds), 1),
            AvgVideoSkips = Math.Round(items.Average(x => x.VideoSkips), 2)
        };
    }

    private static string ResolveStatus(StudentTaskStat stat)
    {
        if (stat.IsCompleted) return "done";
        if (stat.SyntaxErrorCount + stat.LogicErrorCount >= 3) return "struggling";
        if (stat.AttemptCount > 0 || stat.HintCount > 0) return "trying";
        return "none";
    }

    private sealed class RawStudentMetrics
    {
        public Student Student { get; init; } = new();
        public int Completed { get; init; }
        public double ProgressPercent { get; init; }
        public double LearningProgressPercent { get; init; }
        public double TransferProgressPercent { get; init; }
        public int Attempts { get; init; }
        public int SyntaxErrors { get; init; }
        public int LogicErrors { get; init; }
        public int Hints { get; init; }
        public int TimeSeconds { get; init; }
        public int VideoWatchSeconds { get; init; }
        public int VideoSkips { get; init; }
        public bool IsOnline { get; init; }
        public Dictionary<int, StudentTaskStat> TaskMap { get; init; } = new();
        public Dictionary<int, string> StatusMap { get; init; } = new();
    }
}
