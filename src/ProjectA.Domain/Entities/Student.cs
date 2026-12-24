namespace ProjectA.Domain.Entities;

public sealed class Student
{
    public int Id { get; set; }
    public int ClassroomId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string GradeSection { get; set; } = string.Empty;
    public string FieldArea { get; set; } = string.Empty;
    public string ExperimentVersion { get; set; } = "V1";
    public string PinHash { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastActiveAtUtc { get; set; } = DateTime.UtcNow;
}
