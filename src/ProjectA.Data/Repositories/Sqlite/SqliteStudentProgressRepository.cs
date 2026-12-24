using System.Globalization;
using Microsoft.Data.Sqlite;
using ProjectA.Data.Repositories.Abstractions;
using ProjectA.Data.Sqlite;
using ProjectA.Domain.Entities;

namespace ProjectA.Data.Repositories.Sqlite;

public sealed class SqliteStudentProgressRepository : IStudentProgressRepository
{
    private readonly ISqliteConnectionFactory _factory;

    public SqliteStudentProgressRepository(ISqliteConnectionFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseInitialized();
    }

    public IReadOnlyList<StudentTaskStat> GetByStudentId(int studentId)
    {
        var list = new List<StudentTaskStat>();
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, StudentId, TaskId, IsCompleted, AttemptCount, SyntaxErrorCount, LogicErrorCount,
                   HintCount, TimeSpentSeconds, VideoWatchSeconds, VideoSkipCount, CompletedAtUtc, UpdatedAtUtc
            FROM StudentTaskStats
            WHERE StudentId = $sid
            ORDER BY TaskId ASC;
            """;
        cmd.Parameters.AddWithValue("$sid", studentId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public IReadOnlyList<StudentTaskStat> GetByClassroomId(int classroomId)
    {
        var list = new List<StudentTaskStat>();
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT s.Id, s.StudentId, s.TaskId, s.IsCompleted, s.AttemptCount, s.SyntaxErrorCount,
                   s.LogicErrorCount, s.HintCount, s.TimeSpentSeconds, s.VideoWatchSeconds, s.VideoSkipCount, s.CompletedAtUtc, s.UpdatedAtUtc
            FROM StudentTaskStats s
            INNER JOIN Students st ON st.Id = s.StudentId
            WHERE st.ClassroomId = $cid
            ORDER BY s.StudentId ASC, s.TaskId ASC;
            """;
        cmd.Parameters.AddWithValue("$cid", classroomId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public IReadOnlyList<StudentTaskStat> GetAll()
    {
        var list = new List<StudentTaskStat>();
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, StudentId, TaskId, IsCompleted, AttemptCount, SyntaxErrorCount, LogicErrorCount,
                   HintCount, TimeSpentSeconds, VideoWatchSeconds, VideoSkipCount, CompletedAtUtc, UpdatedAtUtc
            FROM StudentTaskStats
            ORDER BY StudentId ASC, TaskId ASC;
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public void RecordEvent(
        int studentId,
        int taskId,
        bool isCompleted,
        int attemptDelta,
        int syntaxErrorDelta,
        int logicErrorDelta,
        int hintDelta,
        int timeDeltaSeconds,
        DateTime utcNow,
        int videoWatchDeltaSeconds = 0,
        int videoSkipDelta = 0)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        string nowIso = utcNow.ToString("O", CultureInfo.InvariantCulture);
        cmd.CommandText = """
            INSERT INTO StudentTaskStats
                (StudentId, TaskId, IsCompleted, AttemptCount, SyntaxErrorCount, LogicErrorCount, HintCount, TimeSpentSeconds, VideoWatchSeconds, VideoSkipCount, CompletedAtUtc, UpdatedAtUtc)
            VALUES
                ($sid, $tid, $done, $att, $syn, $log, $hint, $sec, $vWatch, $vSkip, $compAt, $now)
            ON CONFLICT(StudentId, TaskId) DO UPDATE SET
                IsCompleted = CASE WHEN StudentTaskStats.IsCompleted = 1 OR excluded.IsCompleted = 1 THEN 1 ELSE 0 END,
                AttemptCount = StudentTaskStats.AttemptCount + excluded.AttemptCount,
                SyntaxErrorCount = StudentTaskStats.SyntaxErrorCount + excluded.SyntaxErrorCount,
                LogicErrorCount = StudentTaskStats.LogicErrorCount + excluded.LogicErrorCount,
                HintCount = StudentTaskStats.HintCount + excluded.HintCount,
                TimeSpentSeconds = StudentTaskStats.TimeSpentSeconds + excluded.TimeSpentSeconds,
                VideoWatchSeconds = StudentTaskStats.VideoWatchSeconds + excluded.VideoWatchSeconds,
                VideoSkipCount = StudentTaskStats.VideoSkipCount + excluded.VideoSkipCount,
                CompletedAtUtc = COALESCE(StudentTaskStats.CompletedAtUtc, excluded.CompletedAtUtc),
                UpdatedAtUtc = excluded.UpdatedAtUtc;
            UPDATE Students SET LastActiveAtUtc = $now WHERE Id = $sid;
            """;
        cmd.Parameters.AddWithValue("$sid", studentId);
        cmd.Parameters.AddWithValue("$tid", taskId);
        cmd.Parameters.AddWithValue("$done", isCompleted ? 1 : 0);
        cmd.Parameters.AddWithValue("$att", Math.Max(0, attemptDelta));
        cmd.Parameters.AddWithValue("$syn", Math.Max(0, syntaxErrorDelta));
        cmd.Parameters.AddWithValue("$log", Math.Max(0, logicErrorDelta));
        cmd.Parameters.AddWithValue("$hint", Math.Max(0, hintDelta));
        cmd.Parameters.AddWithValue("$sec", Math.Clamp(timeDeltaSeconds, 0, 3600));
        cmd.Parameters.AddWithValue("$vWatch", Math.Clamp(videoWatchDeltaSeconds, 0, 3600));
        cmd.Parameters.AddWithValue("$vSkip", Math.Max(0, videoSkipDelta));
        cmd.Parameters.AddWithValue("$compAt", isCompleted ? nowIso : DBNull.Value);
        cmd.Parameters.AddWithValue("$now", nowIso);
        cmd.ExecuteNonQuery();
    }

    public void DeleteByStudentId(int studentId)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM StudentTaskStats WHERE StudentId = $sid;";
        cmd.Parameters.AddWithValue("$sid", studentId);
        cmd.ExecuteNonQuery();
    }

    private static StudentTaskStat Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt32(0),
        StudentId = r.GetInt32(1),
        TaskId = r.GetInt32(2),
        IsCompleted = r.GetInt32(3) == 1,
        AttemptCount = r.GetInt32(4),
        SyntaxErrorCount = r.GetInt32(5),
        LogicErrorCount = r.GetInt32(6),
        HintCount = r.GetInt32(7),
        TimeSpentSeconds = r.GetInt32(8),
        VideoWatchSeconds = r.GetInt32(9),
        VideoSkipCount = r.GetInt32(10),
        CompletedAtUtc = r.IsDBNull(11) ? null : DateTime.Parse(r.GetString(11), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        UpdatedAtUtc = DateTime.Parse(r.GetString(12), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
    };
}
