using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using ProjectA.Data.Postgres;
using ProjectA.Data.Repositories.Abstractions;
using ProjectA.Data.Repositories.InMemory;
using ProjectA.Data.Repositories.Postgres;
using ProjectA.Domain.Entities;
using ProjectA.IntegrationTests.Infrastructure;
using ProjectA.Services.Abstractions;
using ProjectA.Services.DTOs;
using ProjectA.Services.Implementations;
using ProjectA.Web.Configuration;
using ProjectA.Web.HealthChecks;
using Xunit;

namespace ProjectA.IntegrationTests;

public sealed class PostgresRepositoryIntegrationTests
{
    private static PostgresConnectionFactory CreateFactory()
    {
        string? url = Environment.GetEnvironmentVariable("TEST_POSTGRES_URL");
        Assert.False(string.IsNullOrWhiteSpace(url), "TEST_POSTGRES_URL must be set to execute PostgreSQL integration tests.");
        return new PostgresConnectionFactory(url!);
    }

    [PostgresFact]
    public async Task PostgresConnectionFactory_EnsureDatabaseInitialized_AndHealthCheck_Succeed()
    {
        using var factory = CreateFactory();
        factory.EnsureDatabaseInitialized();
        factory.EnsureDatabaseInitialized(); // idempotent

        using (var conn = factory.CreateConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT table_name
                FROM information_schema.tables
                WHERE table_schema = 'public'
                  AND table_name IN ('teachers', 'classrooms', 'students', 'studenttaskstats', 'dataprotectionkeys');
                """;
            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) tables.Add(reader.GetString(0));

            Assert.Contains("teachers", tables);
            Assert.Contains("classrooms", tables);
            Assert.Contains("students", tables);
            Assert.Contains("studenttaskstats", tables);
            Assert.Contains("dataprotectionkeys", tables);
        }

        // Verify PostgresXmlRepository persists & reads back DataProtection XML keys
        var xmlRepo = new PostgresXmlRepository(factory);
        string keyName = $"test-key-{Guid.NewGuid():N}";
        xmlRepo.StoreElement(new XElement("key", new XAttribute("id", keyName)), keyName);
        Assert.Contains(xmlRepo.GetAllElements(), el => el.Attribute("id")?.Value == keyName);

        var healthCheck = new PostgresHealthCheck(factory);
        var result = await healthCheck.CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [PostgresFact]
    public void PostgresTeacherRepository_FullLifecycle_WorksEndToEnd()
    {
        using var factory = CreateFactory();
        var repo = new PostgresTeacherRepository(factory);
        string suffix = Guid.NewGuid().ToString("N")[..8];
        string email = $"pg-teacher-{suffix}@puskul.local";
        int? createdId = null;

        try
        {
            var created = repo.Create(new Teacher
            {
                FullName = "Pg Test Admin",
                Email = email,
                PasswordHash = "v1$hash",
                Role = "Admin",
                EmailVerified = false,
                RequireLoginCode = false,
                SecurityStamp = "stamp-1",
                CreatedAtUtc = DateTime.UtcNow
            });
            createdId = created.Id;
            Assert.True(created.Id > 0);

            var byId = repo.GetById(created.Id);
            Assert.NotNull(byId);
            Assert.Equal(email, byId!.Email);
            Assert.False(byId.EmailVerified);

            var byEmailCaseInsensitive = repo.GetByEmail(email.ToUpperInvariant());
            Assert.NotNull(byEmailCaseInsensitive);
            Assert.Equal(created.Id, byEmailCaseInsensitive!.Id);

            Assert.NotNull(repo.GetFirstAdmin());

            repo.SetVerificationCode(created.Id, "vcode-hash", DateTime.UtcNow.AddMinutes(10));
            Assert.Equal("vcode-hash", repo.GetById(created.Id)!.VerificationCodeHash);

            repo.MarkEmailVerified(created.Id);
            var verified = repo.GetById(created.Id)!;
            Assert.True(verified.EmailVerified);
            Assert.Equal(string.Empty, verified.VerificationCodeHash);

            repo.SetLoginCode(created.Id, "lcode-hash", DateTime.UtcNow.AddMinutes(5));
            Assert.Equal("lcode-hash", repo.GetById(created.Id)!.LoginCodeHash);

            repo.ClearLoginCodeAndTouchLastLogin(created.Id, DateTime.UtcNow);
            var afterLogin = repo.GetById(created.Id)!;
            Assert.Equal(string.Empty, afterLogin.LoginCodeHash);
            Assert.NotNull(afterLogin.LastLoginAtUtc);

            repo.UpdateProfile(created.Id, "Pg Updated Name");
            repo.UpdateRole(created.Id, "Teacher");
            repo.UpdateRequireLoginCode(created.Id, true);
            repo.UpdatePasswordAndRotateStamp(created.Id, "v1$newhash", "stamp-2");
            var updated = repo.GetById(created.Id)!;
            Assert.Equal("Pg Updated Name", updated.FullName);
            Assert.Equal("Teacher", updated.Role);
            Assert.True(updated.RequireLoginCode);
            Assert.Equal("v1$newhash", updated.PasswordHash);
            Assert.Equal("stamp-2", updated.SecurityStamp);

            repo.RotateSecurityStamp(created.Id, "stamp-3");
            Assert.Equal("stamp-3", repo.GetById(created.Id)!.SecurityStamp);

            string newEmail = $"pg-confirmed-{suffix}@puskul.local";
            repo.SetPendingEmail(created.Id, newEmail, "pcode-hash", DateTime.UtcNow.AddMinutes(10));
            Assert.Equal(newEmail, repo.GetById(created.Id)!.PendingEmail);
            repo.ClearPendingEmail(created.Id);
            Assert.Equal(string.Empty, repo.GetById(created.Id)!.PendingEmail);

            repo.SetPendingEmail(created.Id, newEmail, "pcode-hash-2", DateTime.UtcNow.AddMinutes(10));
            repo.ConfirmPendingEmail(created.Id, newEmail, "stamp-4");
            var confirmed = repo.GetById(created.Id)!;
            Assert.Equal(newEmail, confirmed.Email);
            Assert.Equal("stamp-4", confirmed.SecurityStamp);

            repo.SetResetCode(created.Id, "rcode-hash", DateTime.UtcNow.AddMinutes(10));
            Assert.Equal("rcode-hash", repo.GetById(created.Id)!.ResetCodeHash);
            repo.CompletePasswordReset(created.Id, "v1$resethash", "stamp-5");
            var afterReset = repo.GetById(created.Id)!;
            Assert.Equal("v1$resethash", afterReset.PasswordHash);
            Assert.Equal(string.Empty, afterReset.ResetCodeHash);
            Assert.Equal(string.Empty, afterReset.LoginCodeHash);
            Assert.Null(afterReset.LoginCodeExpiresAtUtc);
            Assert.Equal("stamp-5", afterReset.SecurityStamp);

            Assert.True(repo.Delete(created.Id));
            createdId = null;
            Assert.Null(repo.GetById(created.Id));
        }
        finally
        {
            if (createdId.HasValue)
                repo.Delete(createdId.Value);
        }
    }

    [PostgresFact]
    public void PostgresClassroomStudentAndProgressRepositories_FullLifecycle_WorksEndToEnd()
    {
        using var factory = CreateFactory();
        var teacherRepo = new PostgresTeacherRepository(factory);
        var classroomRepo = new PostgresClassroomRepository(factory);
        var studentRepo = new PostgresStudentRepository(factory);
        var progressRepo = new PostgresStudentProgressRepository(factory);

        string suffix = Guid.NewGuid().ToString("N")[..8];
        int? teacherId = null;

        try
        {
            var teacher = teacherRepo.Create(new Teacher
            {
                FullName = "Pg Classroom Owner",
                Email = $"pg-owner-{suffix}@puskul.local",
                PasswordHash = "v1$hash",
                Role = "Admin",
                EmailVerified = true,
                SecurityStamp = "s1",
                CreatedAtUtc = DateTime.UtcNow
            });
            teacherId = teacher.Id;

            string joinCode = $"PG{suffix[..4].ToUpperInvariant()}";
            var classroom = classroomRepo.Create(new Classroom
            {
                TeacherId = teacher.Id,
                Name = "PG 6-A BİLSEM",
                JoinCode = joinCode,
                MaxUnlockedChapter = 1,
                IsActive = true,
                AnnouncementText = "Hoş geldiniz",
                TargetStartTask = 1,
                TargetEndTask = 5,
                IsJoinOpen = true,
                ShowLeaderboard = false,
                CreatedAtUtc = DateTime.UtcNow
            });
            Assert.True(classroom.Id > 0);
            Assert.Single(classroomRepo.GetByTeacherId(teacher.Id));
            Assert.Equal(classroom.Id, classroomRepo.GetByJoinCode(joinCode.ToLowerInvariant())?.Id);

            Assert.True(classroomRepo.UpdateMaxUnlockedChapter(classroom.Id, teacher.Id, 2));
            Assert.True(classroomRepo.UpdateSettings(classroom.Id, teacher.Id, "Güncel duyuru", 1, 0, DateTime.UtcNow.AddDays(3), true, true));
            string rotatedCode = $"NR{suffix[..4].ToUpperInvariant()}";
            Assert.True(classroomRepo.UpdateJoinCode(classroom.Id, teacher.Id, rotatedCode));

            var reloadedClass = classroomRepo.GetById(classroom.Id)!;
            Assert.Equal(2, reloadedClass.MaxUnlockedChapter);
            Assert.Equal(0, reloadedClass.TargetEndTask);
            Assert.Equal("Güncel duyuru", reloadedClass.AnnouncementText);
            Assert.Equal(rotatedCode, reloadedClass.JoinCode);
            Assert.True(reloadedClass.ShowLeaderboard);

            var student = studentRepo.Create(new Student
            {
                ClassroomId = classroom.Id,
                FullName = "Deniz Arslan",
                GradeSection = "6. Sınıf",
                FieldArea = "Genel Yetenek",
                CreatedAtUtc = DateTime.UtcNow,
                LastActiveAtUtc = DateTime.UtcNow
            });
            Assert.True(student.Id > 0);
            Assert.Equal(student.Id, studentRepo.FindInClassroom(classroom.Id, "deniz arslan", "6. sınıf")?.Id);
            Assert.Single(studentRepo.GetByClassroomId(classroom.Id));
            Assert.Contains(studentRepo.GetAll(), s => s.Id == student.Id);

            // Duplicate (ClassroomId, lower(FullName), lower(GradeSection)) must violate unique index.
            // Note: Keep Turkish dotless 'ı' in GradeSection so en_US.utf8/C.UTF-8 lower() folds identically to "6. Sınıf".
            var dupEx = Assert.Throws<PostgresException>(() => studentRepo.Create(new Student
            {
                ClassroomId = classroom.Id,
                FullName = "DENIZ ARSLAN",
                GradeSection = "6. sınıf",
                FieldArea = "Genel Yetenek",
                CreatedAtUtc = DateTime.UtcNow,
                LastActiveAtUtc = DateTime.UtcNow
            }));
            Assert.Equal("23505", dupEx.SqlState);

            Assert.True(studentRepo.UpdateFullName(student.Id, classroom.Id, "Deniz Arslan Yıldız"));
            studentRepo.TouchLastActive(student.Id, DateTime.UtcNow.AddMinutes(1));
            Assert.Equal("Deniz Arslan Yıldız", studentRepo.GetById(student.Id)!.FullName);

            // Progress upsert accumulation & sticky completion timestamp
            var t1 = DateTime.UtcNow.AddMinutes(-2);
            var t2 = DateTime.UtcNow.AddMinutes(-1);
            var t3 = DateTime.UtcNow;

            progressRepo.RecordEvent(student.Id, 1, isCompleted: false, attemptDelta: 1, syntaxErrorDelta: 0, logicErrorDelta: 1, hintDelta: 1, timeDeltaSeconds: 20, utcNow: t1);
            progressRepo.RecordEvent(student.Id, 1, isCompleted: true, attemptDelta: 1, syntaxErrorDelta: 0, logicErrorDelta: 0, hintDelta: 0, timeDeltaSeconds: 15, utcNow: t2);
            progressRepo.RecordEvent(student.Id, 1, isCompleted: false, attemptDelta: -5, syntaxErrorDelta: 0, logicErrorDelta: 0, hintDelta: 1, timeDeltaSeconds: 9999, utcNow: t3);

            var stats = progressRepo.GetByStudentId(student.Id);
            var task1Stat = Assert.Single(stats);
            Assert.True(task1Stat.IsCompleted);
            Assert.Equal(2, task1Stat.AttemptCount);
            Assert.Equal(1, task1Stat.LogicErrorCount);
            Assert.Equal(2, task1Stat.HintCount);
            Assert.Equal(20 + 15 + 3600, task1Stat.TimeSpentSeconds);
            Assert.NotNull(task1Stat.CompletedAtUtc);
            Assert.Equal(t2.ToString("O"), task1Stat.CompletedAtUtc!.Value.ToString("O"));
            Assert.Equal(t3.ToString("O"), studentRepo.GetById(student.Id)!.LastActiveAtUtc.ToString("O"));

            Assert.Single(progressRepo.GetByClassroomId(classroom.Id));
            Assert.Contains(progressRepo.GetAll(), p => p.StudentId == student.Id && p.TaskId == 1);

            progressRepo.DeleteByStudentId(student.Id);
            Assert.Empty(progressRepo.GetByStudentId(student.Id));

            // Re-insert progress and verify ON DELETE CASCADE from Teacher -> Classroom -> Student -> StudentTaskStats
            progressRepo.RecordEvent(student.Id, 1, true, 1, 0, 0, 0, 10, DateTime.UtcNow);
            Assert.True(teacherRepo.Delete(teacher.Id));
            teacherId = null;

            Assert.Null(classroomRepo.GetById(classroom.Id));
            Assert.Null(studentRepo.GetById(student.Id));
            Assert.Empty(progressRepo.GetByStudentId(student.Id));
        }
        finally
        {
            if (teacherId.HasValue)
                teacherRepo.Delete(teacherId.Value);
        }
    }

    [PostgresFact]
    public void Postgres_EndToEnd_StudentSessionAndResearchAnalytics_Works()
    {
        using var factory = CreateFactory();
        var teacherRepo = new PostgresTeacherRepository(factory);
        var classroomRepo = new PostgresClassroomRepository(factory);
        var studentRepo = new PostgresStudentRepository(factory);
        var progressRepo = new PostgresStudentProgressRepository(factory);
        var taskRepo = new InMemoryPythonTaskRepository();

        var authService = new TeacherAuthService(teacherRepo);
        var studentService = new StudentSessionService(classroomRepo, studentRepo, progressRepo, teacherRepo);
        var researchService = new ResearchAnalyticsService(studentRepo, progressRepo, taskRepo);

        string suffix = Guid.NewGuid().ToString("N")[..8];
        var admin = authService.EnsureVerifiedTeacher(
            "Admin",
            $"pg-e2e-admin-{suffix}@puskul.local",
            "StrongPgPass!2026",
            requireLoginCode: false,
            role: "Admin",
            syncPasswordAndRole: true);

        int? studentId = null;
        try
        {
            var joined = studentService.StartResearchSession($"PG Öğrenci {suffix}", "7. Sınıf", "Genel Yetenek");
            Assert.True(joined.Success);
            Assert.NotNull(joined.Data);
            studentId = joined.Data!.StudentId;

            Assert.True(studentService.IsTaskUnlockedForStudent(studentId.Value, 1));
            Assert.True(studentService.IsTaskUnlockedForStudent(studentId.Value, 2));
            Assert.False(studentService.IsTaskUnlockedForStudent(studentId.Value, 99));

            Assert.True(studentService.RecordTelemetry(studentId.Value, new TelemetryEventDto
            {
                TaskId = 1,
                EventType = "complete",
                ElapsedSeconds = 25
            }));

            Assert.True(studentService.IsTaskUnlockedForStudent(studentId.Value, 2));

            var dashboard = researchService.BuildResearchDashboard();
            Assert.Contains(dashboard.Students, s => s.StudentId == studentId.Value && s.CompletedCount == 1);
        }
        finally
        {
            if (studentId.HasValue)
                researchService.DeleteStudent(studentId.Value);
            teacherRepo.Delete(admin.Id);
        }
    }

    [PostgresFact]
    public async Task Postgres_WebApplicationFactory_HealthReadyAndStudentJoin_WorksEndToEnd()
    {
        string? url = Environment.GetEnvironmentVariable("TEST_POSTGRES_URL");
        Assert.False(string.IsNullOrWhiteSpace(url), "TEST_POSTGRES_URL must be set to execute PostgreSQL integration tests.");

        string suffix = Guid.NewGuid().ToString("N")[..8];
        string adminUser = $"pghttpadmin{suffix}";
        using var factory = new PuskulWebApplicationFactory(
            environmentName: "Production",
            adminUsername: adminUser,
            adminPassword: PuskulWebApplicationFactory.DefaultTestAdminPassword,
            postgresUrl: url);

        using var client = factory.CreateHttpsClient(allowAutoRedirect: false);

        int? createdStudentId = null;
        try
        {
            using var ready = await client.GetAsync("/health/ready");
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
            Assert.Equal("Healthy", await ready.Content.ReadAsStringAsync());

            string token = await AntiforgeryTestHelper.FetchVerificationTokenAsync(client, "/Katil");
            using var joinContent = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["fullName"] = $"PG HTTP Ogrenci {suffix}",
                ["gradeSection"] = "6. Sınıf",
                ["fieldArea"] = "Genel Yetenek"
            });

            using var joinResp = await client.PostAsync("/Katil", joinContent);
            Assert.Equal(HttpStatusCode.Redirect, joinResp.StatusCode);
            Assert.Equal("/Akademi", joinResp.Headers.Location?.OriginalString);

            using var stateResp = await client.GetAsync("/api/student/state");
            Assert.Equal(HttpStatusCode.OK, stateResp.StatusCode);
            using var stateDoc = JsonDocument.Parse(await stateResp.Content.ReadAsStringAsync());
            Assert.True(stateDoc.RootElement.GetProperty("active").GetBoolean());
            createdStudentId = stateDoc.RootElement.GetProperty("studentId").GetInt32();
        }
        finally
        {
            if (createdStudentId.HasValue)
            {
                var research = factory.Services.GetRequiredService<IResearchAnalyticsService>();
                research.DeleteStudent(createdStudentId.Value);
            }

            var teacherRepo = factory.Services.GetRequiredService<ITeacherRepository>();
            var seededAdmin = teacherRepo.GetByEmail($"{adminUser}@puskul.local");
            if (seededAdmin != null)
                teacherRepo.Delete(seededAdmin.Id);
        }
    }
}
