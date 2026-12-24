namespace ProjectA.Domain.Entities;

public sealed class StudentTaskStat
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public int TaskId { get; set; }
    public bool IsCompleted { get; set; }
    public int AttemptCount { get; set; }
    public int SyntaxErrorCount { get; set; }
    public int LogicErrorCount { get; set; }
    public int HintCount { get; set; }
    public int TimeSpentSeconds { get; set; }
    public int VideoWatchSeconds { get; set; }
    public int VideoSkipCount { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
