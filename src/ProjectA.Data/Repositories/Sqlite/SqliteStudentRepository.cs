using System.Globalization;
using Microsoft.Data.Sqlite;
using ProjectA.Data.Repositories.Abstractions;
using ProjectA.Data.Sqlite;
using ProjectA.Domain.Entities;

namespace ProjectA.Data.Repositories.Sqlite;

public sealed class SqliteStudentRepository : IStudentRepository
{
    private readonly ISqliteConnectionFactory _factory;

    public SqliteStudentRepository(ISqliteConnectionFactory factory)
    {
        _factory = factory;
        _factory.EnsureDatabaseInitialized();
    }

    private const string SelectColumns =
        "Id, ClassroomId, FullName, GradeSection, FieldArea, ExperimentVersion, PinHash, CreatedAtUtc, LastActiveAtUtc";

    public Student? GetById(int id)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {SelectColumns} FROM Students WHERE Id = $id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public Student? FindInClassroom(int classroomId, string fullName, string gradeSection)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM Students
            WHERE ClassroomId = $cid AND FullName = $name COLLATE NOCASE AND GradeSection = $grade COLLATE NOCASE
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$cid", classroomId);
        cmd.Parameters.AddWithValue("$name", fullName.Trim());
        cmd.Parameters.AddWithValue("$grade", gradeSection.Trim());
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public IReadOnlyList<Student> GetByClassroomId(int classroomId)
    {
        var list = new List<Student>();
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM Students
            WHERE ClassroomId = $cid
            ORDER BY LastActiveAtUtc DESC, FullName ASC;
            """;
        cmd.Parameters.AddWithValue("$cid", classroomId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public IReadOnlyList<Student> GetAll()
    {
        var list = new List<Student>();
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {SelectColumns} FROM Students ORDER BY LastActiveAtUtc DESC, FullName ASC;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) list.Add(Map(reader));
        return list;
    }

    public Student Create(Student student)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Students (ClassroomId, FullName, GradeSection, FieldArea, ExperimentVersion, PinHash, CreatedAtUtc, LastActiveAtUtc)
            VALUES ($cid, $name, $grade, $field, $version, $pinHash, $created, $active);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$cid", student.ClassroomId);
        cmd.Parameters.AddWithValue("$name", student.FullName.Trim());
        cmd.Parameters.AddWithValue("$grade", student.GradeSection.Trim());
        cmd.Parameters.AddWithValue("$field", string.IsNullOrWhiteSpace(student.FieldArea) ? "Diğer" : student.FieldArea.Trim());
        cmd.Parameters.AddWithValue("$version", string.IsNullOrWhiteSpace(student.ExperimentVersion) ? "V1" : student.ExperimentVersion.Trim().ToUpperInvariant());
        cmd.Parameters.AddWithValue("$pinHash", student.PinHash ?? string.Empty);
        cmd.Parameters.AddWithValue("$created", student.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$active", student.LastActiveAtUtc.ToString("O", CultureInfo.InvariantCulture));
        student.Id = Convert.ToInt32(cmd.ExecuteScalar());
        return student;
    }

    public void TouchLastActive(int studentId, DateTime utcNow)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Students SET LastActiveAtUtc = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$now", utcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$id", studentId);
        cmd.ExecuteNonQuery();
    }

    public bool UpdateFullName(int studentId, int classroomId, string newFullName)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Students SET FullName = $name WHERE Id = $id AND ClassroomId = $cid;";
        cmd.Parameters.AddWithValue("$name", newFullName.Trim());
        cmd.Parameters.AddWithValue("$id", studentId);
        cmd.Parameters.AddWithValue("$cid", classroomId);
        return cmd.ExecuteNonQuery() > 0;
    }

    public bool Delete(int studentId, int classroomId)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Students WHERE Id = $id AND ClassroomId = $cid;";
        cmd.Parameters.AddWithValue("$id", studentId);
        cmd.Parameters.AddWithValue("$cid", classroomId);
        return cmd.ExecuteNonQuery() > 0;
    }

    private static Student Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt32(0),
        ClassroomId = r.GetInt32(1),
        FullName = r.GetString(2),
        GradeSection = r.GetString(3),
        FieldArea = r.IsDBNull(4) ? "Diğer" : r.GetString(4),
        ExperimentVersion = r.IsDBNull(5) ? "V1" : r.GetString(5),
        PinHash = r.IsDBNull(6) ? string.Empty : r.GetString(6),
        CreatedAtUtc = DateTime.Parse(r.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        LastActiveAtUtc = DateTime.Parse(r.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
    };
}
