using Microsoft.Data.Sqlite;

namespace ProjectA.Data.Sqlite;

public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    private readonly string _connectionString;
    private readonly object _initLock = new();
    private bool _initialized;

    public SqliteConnectionFactory(string databasePath)
    {
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Default
        }.ToString();
    }

    public SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    public void EnsureDatabaseInitialized()
    {
        if (_initialized) return;
        lock (_initLock)
        {
            if (_initialized) return;
            using var conn = CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;

                CREATE TABLE IF NOT EXISTS Teachers (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    FullName TEXT NOT NULL,
                    Email TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    PasswordHash TEXT NOT NULL,
                    EmailVerified INTEGER NOT NULL DEFAULT 0,
                    Role TEXT NOT NULL DEFAULT 'Teacher',
                    VerificationCodeHash TEXT NOT NULL DEFAULT '',
                    VerificationExpiresAtUtc TEXT NULL,
                    RequireLoginCode INTEGER NOT NULL DEFAULT 0,
                    SecurityStamp TEXT NOT NULL DEFAULT '',
                    LastLoginAtUtc TEXT NULL,
                    LoginCodeHash TEXT NOT NULL DEFAULT '',
                    LoginCodeExpiresAtUtc TEXT NULL,
                    PendingEmail TEXT NOT NULL DEFAULT '',
                    PendingEmailCodeHash TEXT NOT NULL DEFAULT '',
                    PendingEmailExpiresAtUtc TEXT NULL,
                    ResetCodeHash TEXT NOT NULL DEFAULT '',
                    ResetCodeExpiresAtUtc TEXT NULL,
                    CreatedAtUtc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS Classrooms (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    TeacherId INTEGER NOT NULL,
                    Name TEXT NOT NULL,
                    JoinCode TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    MaxUnlockedChapter INTEGER NOT NULL DEFAULT 3,
                    IsActive INTEGER NOT NULL DEFAULT 1,
                    CreatedAtUtc TEXT NOT NULL,
                    AnnouncementText TEXT NOT NULL DEFAULT '',
                    TargetStartTask INTEGER NOT NULL DEFAULT 1,
                    TargetEndTask INTEGER NOT NULL DEFAULT 0,
                    TargetDueDateUtc TEXT NULL,
                    IsJoinOpen INTEGER NOT NULL DEFAULT 1,
                    ShowLeaderboard INTEGER NOT NULL DEFAULT 0,
                    FOREIGN KEY (TeacherId) REFERENCES Teachers(Id) ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS IX_Classrooms_TeacherId
                    ON Classrooms(TeacherId) WHERE IsActive = 1;

                CREATE TABLE IF NOT EXISTS Students (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ClassroomId INTEGER NOT NULL,
                    FullName TEXT NOT NULL,
                    GradeSection TEXT NOT NULL,
                    FieldArea TEXT NOT NULL DEFAULT 'Diğer',
                    ExperimentVersion TEXT NOT NULL DEFAULT 'V1',
                    PinHash TEXT NOT NULL DEFAULT '',
                    CreatedAtUtc TEXT NOT NULL,
                    LastActiveAtUtc TEXT NOT NULL,
                    FOREIGN KEY (ClassroomId) REFERENCES Classrooms(Id) ON DELETE CASCADE
                );

                CREATE UNIQUE INDEX IF NOT EXISTS IX_Students_Class_Name_Grade
                    ON Students(ClassroomId, FullName COLLATE NOCASE, GradeSection COLLATE NOCASE);

                CREATE INDEX IF NOT EXISTS IX_Students_Classroom_LastActive
                    ON Students(ClassroomId, LastActiveAtUtc DESC);

                CREATE INDEX IF NOT EXISTS IX_Students_GradeSection
                    ON Students(GradeSection);

                CREATE INDEX IF NOT EXISTS IX_Students_FieldArea
                    ON Students(FieldArea);

                CREATE TABLE IF NOT EXISTS StudentTaskStats (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    StudentId INTEGER NOT NULL,
                    TaskId INTEGER NOT NULL,
                    IsCompleted INTEGER NOT NULL DEFAULT 0,
                    AttemptCount INTEGER NOT NULL DEFAULT 0,
                    SyntaxErrorCount INTEGER NOT NULL DEFAULT 0,
                    LogicErrorCount INTEGER NOT NULL DEFAULT 0,
                    HintCount INTEGER NOT NULL DEFAULT 0,
                    TimeSpentSeconds INTEGER NOT NULL DEFAULT 0,
                    VideoWatchSeconds INTEGER NOT NULL DEFAULT 0,
                    VideoSkipCount INTEGER NOT NULL DEFAULT 0,
                    CompletedAtUtc TEXT NULL,
                    UpdatedAtUtc TEXT NOT NULL,
                    FOREIGN KEY (StudentId) REFERENCES Students(Id) ON DELETE CASCADE,
                    UNIQUE (StudentId, TaskId)
                );

                CREATE INDEX IF NOT EXISTS IX_StudentTaskStats_TaskId
                    ON StudentTaskStats(TaskId);
                """;
            cmd.ExecuteNonQuery();
            EnsureTeacherColumns(conn);
            EnsureClassroomColumns(conn);
            EnsureStudentColumns(conn);
            EnsureStudentTaskStatColumns(conn);
            _initialized = true;
        }
    }

    private static void EnsureTeacherColumns(SqliteConnection conn)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var info = conn.CreateCommand())
        {
            info.CommandText = "PRAGMA table_info(Teachers);";
            using var r = info.ExecuteReader();
            while (r.Read()) existing.Add(r.GetString(1));
        }

        // Legacy teachers created before email verification stay verified (DEFAULT 1)
        var migrations = new (string Column, string Sql)[]
        {
            ("EmailVerified", "ALTER TABLE Teachers ADD COLUMN EmailVerified INTEGER NOT NULL DEFAULT 1;"),
            ("Role", "ALTER TABLE Teachers ADD COLUMN Role TEXT NOT NULL DEFAULT 'Teacher';"),
            ("VerificationCodeHash", "ALTER TABLE Teachers ADD COLUMN VerificationCodeHash TEXT NOT NULL DEFAULT '';"),
            ("VerificationExpiresAtUtc", "ALTER TABLE Teachers ADD COLUMN VerificationExpiresAtUtc TEXT NULL;"),
            ("RequireLoginCode", "ALTER TABLE Teachers ADD COLUMN RequireLoginCode INTEGER NOT NULL DEFAULT 0;"),
            ("SecurityStamp", "ALTER TABLE Teachers ADD COLUMN SecurityStamp TEXT NOT NULL DEFAULT '';"),
            ("LastLoginAtUtc", "ALTER TABLE Teachers ADD COLUMN LastLoginAtUtc TEXT NULL;"),
            ("LoginCodeHash", "ALTER TABLE Teachers ADD COLUMN LoginCodeHash TEXT NOT NULL DEFAULT '';"),
            ("LoginCodeExpiresAtUtc", "ALTER TABLE Teachers ADD COLUMN LoginCodeExpiresAtUtc TEXT NULL;"),
            ("PendingEmail", "ALTER TABLE Teachers ADD COLUMN PendingEmail TEXT NOT NULL DEFAULT '';"),
            ("PendingEmailCodeHash", "ALTER TABLE Teachers ADD COLUMN PendingEmailCodeHash TEXT NOT NULL DEFAULT '';"),
            ("PendingEmailExpiresAtUtc", "ALTER TABLE Teachers ADD COLUMN PendingEmailExpiresAtUtc TEXT NULL;"),
            ("ResetCodeHash", "ALTER TABLE Teachers ADD COLUMN ResetCodeHash TEXT NOT NULL DEFAULT '';"),
            ("ResetCodeExpiresAtUtc", "ALTER TABLE Teachers ADD COLUMN ResetCodeExpiresAtUtc TEXT NULL;")
        };

        foreach (var (col, sql) in migrations)
        {
            if (existing.Contains(col)) continue;
            using var alter = conn.CreateCommand();
            alter.CommandText = sql;
            alter.ExecuteNonQuery();
        }
    }

    private static void EnsureStudentColumns(SqliteConnection conn)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var info = conn.CreateCommand())
        {
            info.CommandText = "PRAGMA table_info(Students);";
            using var r = info.ExecuteReader();
            while (r.Read()) existing.Add(r.GetString(1));
        }

        if (!existing.Contains("PinHash"))
        {
            using var alter = conn.CreateCommand();
            alter.CommandText = "ALTER TABLE Students ADD COLUMN PinHash TEXT NOT NULL DEFAULT '';";
            alter.ExecuteNonQuery();
        }
        if (!existing.Contains("FieldArea"))
        {
            using var alter = conn.CreateCommand();
            alter.CommandText = "ALTER TABLE Students ADD COLUMN FieldArea TEXT NOT NULL DEFAULT 'Diğer';";
            alter.ExecuteNonQuery();
        }
        if (!existing.Contains("ExperimentVersion"))
        {
            using var alter = conn.CreateCommand();
            alter.CommandText = "ALTER TABLE Students ADD COLUMN ExperimentVersion TEXT NOT NULL DEFAULT 'V1';";
            alter.ExecuteNonQuery();
        }
        using (var idx = conn.CreateCommand())
        {
            idx.CommandText = "CREATE INDEX IF NOT EXISTS IX_Students_ExperimentVersion ON Students(ExperimentVersion);";
            idx.ExecuteNonQuery();
        }
    }

    private static void EnsureStudentTaskStatColumns(SqliteConnection conn)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var info = conn.CreateCommand())
        {
            info.CommandText = "PRAGMA table_info(StudentTaskStats);";
            using var r = info.ExecuteReader();
            while (r.Read()) existing.Add(r.GetString(1));
        }

        if (!existing.Contains("VideoWatchSeconds"))
        {
            using var alter = conn.CreateCommand();
            alter.CommandText = "ALTER TABLE StudentTaskStats ADD COLUMN VideoWatchSeconds INTEGER NOT NULL DEFAULT 0;";
            alter.ExecuteNonQuery();
        }
        if (!existing.Contains("VideoSkipCount"))
        {
            using var alter = conn.CreateCommand();
            alter.CommandText = "ALTER TABLE StudentTaskStats ADD COLUMN VideoSkipCount INTEGER NOT NULL DEFAULT 0;";
            alter.ExecuteNonQuery();
        }
    }

    private static void EnsureClassroomColumns(SqliteConnection conn)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var info = conn.CreateCommand())
        {
            info.CommandText = "PRAGMA table_info(Classrooms);";
            using var r = info.ExecuteReader();
            while (r.Read()) existing.Add(r.GetString(1));
        }

        var migrations = new (string Column, string Sql)[]
        {
            ("AnnouncementText", "ALTER TABLE Classrooms ADD COLUMN AnnouncementText TEXT NOT NULL DEFAULT '';"),
            ("TargetStartTask", "ALTER TABLE Classrooms ADD COLUMN TargetStartTask INTEGER NOT NULL DEFAULT 1;"),
            ("TargetEndTask", "ALTER TABLE Classrooms ADD COLUMN TargetEndTask INTEGER NOT NULL DEFAULT 0;"),
            ("TargetDueDateUtc", "ALTER TABLE Classrooms ADD COLUMN TargetDueDateUtc TEXT NULL;"),
            ("IsJoinOpen", "ALTER TABLE Classrooms ADD COLUMN IsJoinOpen INTEGER NOT NULL DEFAULT 1;"),
            ("ShowLeaderboard", "ALTER TABLE Classrooms ADD COLUMN ShowLeaderboard INTEGER NOT NULL DEFAULT 0;")
        };

        foreach (var (col, sql) in migrations)
        {
            if (existing.Contains(col)) continue;
            using var alter = conn.CreateCommand();
            alter.CommandText = sql;
            alter.ExecuteNonQuery();
        }
    }
}
