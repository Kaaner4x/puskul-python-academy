using Npgsql;

namespace ProjectA.Data.Postgres;

public sealed class PostgresConnectionFactory : IPostgresConnectionFactory, IDisposable
{
    private readonly string _connectionString;
    private readonly NpgsqlDataSource _dataSource;
    private readonly object _initLock = new();
    private bool _initialized;

    public PostgresConnectionFactory(string rawConnectionString, bool? isProduction = null)
    {
        _connectionString = NormalizeConnectionString(rawConnectionString, isProduction);
        _dataSource = NpgsqlDataSource.Create(_connectionString);
    }

    public static string NormalizeConnectionString(string raw, bool? isProduction = null)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new ArgumentException("PostgreSQL connection string cannot be empty.", nameof(raw));

        bool enforceProductionSsl = isProduction ?? IsProductionEnvironment();
        string trimmed = raw.Trim();
        if (!trimmed.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            var adoBuilder = new NpgsqlConnectionStringBuilder(trimmed);
            if (!trimmed.Contains("Ssl Mode", StringComparison.OrdinalIgnoreCase) &&
                !trimmed.Contains("SslMode", StringComparison.OrdinalIgnoreCase))
            {
                adoBuilder.SslMode = SslMode.Require;
            }
            adoBuilder.Pooling = true;
            if (!trimmed.Contains("Max Pool Size", StringComparison.OrdinalIgnoreCase) &&
                !trimmed.Contains("MaxPoolSize", StringComparison.OrdinalIgnoreCase))
            {
                adoBuilder.MaxPoolSize = 20;
            }
            if (!trimmed.Contains("Timeout", StringComparison.OrdinalIgnoreCase))
            {
                adoBuilder.Timeout = 15;
            }
            ValidateProductionSsl(adoBuilder.SslMode, adoBuilder.Host, enforceProductionSsl);
            return adoBuilder.ConnectionString;
        }

        var uri = new Uri(trimmed);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
            SslMode = SslMode.Require,
            Pooling = true,
            MinPoolSize = 0,
            MaxPoolSize = 20,
            Timeout = 15
        };

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            int sep = uri.UserInfo.IndexOf(':');
            if (sep >= 0)
            {
                builder.Username = Uri.UnescapeDataString(uri.UserInfo[..sep]);
                builder.Password = Uri.UnescapeDataString(uri.UserInfo[(sep + 1)..]);
            }
            else
            {
                builder.Username = Uri.UnescapeDataString(uri.UserInfo);
            }
        }

        if (!string.IsNullOrEmpty(uri.Query))
        {
            foreach (string pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string key = Uri.UnescapeDataString(pair[..eq]).Trim().ToLowerInvariant();
                string val = Uri.UnescapeDataString(pair[(eq + 1)..]).Trim().ToLowerInvariant();
                if (key == "sslmode")
                {
                    builder.SslMode = val switch
                    {
                        "disable" => SslMode.Disable,
                        "allow" => SslMode.Allow,
                        "prefer" => SslMode.Prefer,
                        "verify-ca" => SslMode.VerifyCA,
                        "verify-full" => SslMode.VerifyFull,
                        _ => SslMode.Require
                    };
                }
            }
        }

        ValidateProductionSsl(builder.SslMode, builder.Host, enforceProductionSsl);

        return builder.ConnectionString;
    }

    private static void ValidateProductionSsl(SslMode sslMode, string? host, bool enforceProductionSsl)
    {
        if (!enforceProductionSsl || IsLoopbackHost(host)) return;
        if (sslMode is SslMode.Disable or SslMode.Allow or SslMode.Prefer)
        {
            throw new InvalidOperationException("PostgreSQL SSL cannot be disabled or downgraded in Production.");
        }
    }

    private static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        string trimmed = host.Trim();
        return string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "127.0.0.1", StringComparison.Ordinal)
            || string.Equals(trimmed, "::1", StringComparison.Ordinal);
    }

    private static bool IsProductionEnvironment()
    {
        string env = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            ?? string.Empty;
        return string.Equals(env, "Production", StringComparison.OrdinalIgnoreCase);
    }

    public NpgsqlConnection CreateConnection()
    {
        return _dataSource.OpenConnection();
    }

    public void Dispose()
    {
        _dataSource.Dispose();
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
                CREATE TABLE IF NOT EXISTS Teachers (
                    Id INTEGER GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    FullName TEXT NOT NULL,
                    Email TEXT NOT NULL UNIQUE,
                    PasswordHash TEXT NOT NULL,
                    Role TEXT NOT NULL DEFAULT 'Teacher',
                    IsEmailVerified INTEGER NOT NULL DEFAULT 0,
                    VerificationCodeHash TEXT NULL,
                    VerificationExpiresAtUtc TEXT NULL,
                    RequireLoginCode INTEGER NOT NULL DEFAULT 0,
                    LoginCodeHash TEXT NULL,
                    LoginCodeExpiresAtUtc TEXT NULL,
                    PendingEmail TEXT NULL,
                    PendingEmailCodeHash TEXT NULL,
                    PendingEmailExpiresAtUtc TEXT NULL,
                    ResetCodeHash TEXT NULL,
                    ResetCodeExpiresAtUtc TEXT NULL,
                    SecurityStamp TEXT NOT NULL DEFAULT '',
                    CreatedAtUtc TEXT NOT NULL,
                    LastLoginAtUtc TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS Classrooms (
                    Id INTEGER GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    TeacherId INTEGER NOT NULL REFERENCES Teachers(Id) ON DELETE CASCADE,
                    Name TEXT NOT NULL,
                    JoinCode TEXT NOT NULL UNIQUE,
                    MaxUnlockedChapter INTEGER NOT NULL DEFAULT 3,
                    IsActive INTEGER NOT NULL DEFAULT 1,
                    AnnouncementText TEXT NOT NULL DEFAULT '',
                    TargetStartTask INTEGER NOT NULL DEFAULT 1,
                    TargetEndTask INTEGER NOT NULL DEFAULT 0,
                    TargetDueDateUtc TEXT NULL,
                    IsJoinOpen INTEGER NOT NULL DEFAULT 1,
                    ShowLeaderboard INTEGER NOT NULL DEFAULT 0,
                    CreatedAtUtc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS Students (
                    Id INTEGER GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    ClassroomId INTEGER NOT NULL REFERENCES Classrooms(Id) ON DELETE CASCADE,
                    FullName TEXT NOT NULL,
                    GradeSection TEXT NOT NULL,
                    FieldArea TEXT NOT NULL DEFAULT 'Genel Yetenek',
                    ExperimentVersion TEXT NOT NULL DEFAULT 'V1',
                    PinHash TEXT NOT NULL DEFAULT '',
                    CreatedAtUtc TEXT NOT NULL,
                    LastActiveAtUtc TEXT NOT NULL
                );

                ALTER TABLE Students ADD COLUMN IF NOT EXISTS ExperimentVersion TEXT NOT NULL DEFAULT 'V1';

                CREATE TABLE IF NOT EXISTS StudentTaskStats (
                    Id INTEGER GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    StudentId INTEGER NOT NULL REFERENCES Students(Id) ON DELETE CASCADE,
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
                    UNIQUE (StudentId, TaskId)
                );

                ALTER TABLE StudentTaskStats ADD COLUMN IF NOT EXISTS VideoWatchSeconds INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE StudentTaskStats ADD COLUMN IF NOT EXISTS VideoSkipCount INTEGER NOT NULL DEFAULT 0;

                CREATE TABLE IF NOT EXISTS DataProtectionKeys (
                    Id INTEGER GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    FriendlyName TEXT NOT NULL,
                    Xml TEXT NOT NULL,
                    CreatedAtUtc TEXT NOT NULL
                );

                CREATE UNIQUE INDEX IF NOT EXISTS IX_Teachers_Email_Lower
                    ON Teachers (lower(Email));
                CREATE UNIQUE INDEX IF NOT EXISTS IX_Classrooms_JoinCode_Upper
                    ON Classrooms (upper(JoinCode));
                CREATE UNIQUE INDEX IF NOT EXISTS IX_Students_Class_Name_Grade
                    ON Students (ClassroomId, lower(FullName), lower(GradeSection));
                CREATE INDEX IF NOT EXISTS IX_Students_ClassroomId ON Students (ClassroomId);
                CREATE INDEX IF NOT EXISTS IX_Students_Classroom_LastActive
                    ON Students (ClassroomId, LastActiveAtUtc DESC);
                CREATE INDEX IF NOT EXISTS IX_Students_GradeSection ON Students (GradeSection);
                CREATE INDEX IF NOT EXISTS IX_Students_FieldArea ON Students (FieldArea);
                CREATE INDEX IF NOT EXISTS IX_Students_ExperimentVersion ON Students (ExperimentVersion);
                CREATE INDEX IF NOT EXISTS IX_Classrooms_TeacherId ON Classrooms (TeacherId);
                CREATE INDEX IF NOT EXISTS IX_Progress_StudentId ON StudentTaskStats (StudentId);
                CREATE INDEX IF NOT EXISTS IX_Progress_TaskId ON StudentTaskStats (TaskId);
                """;
            cmd.ExecuteNonQuery();
            _initialized = true;
        }
    }
}
