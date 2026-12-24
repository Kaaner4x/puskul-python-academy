using ProjectA.Services.DTOs;

namespace ProjectA.Services.Abstractions;

public interface IStudentSessionService
{
    ServiceResult<StudentJoinResultDto> StartResearchSession(string? fullName, string gradeSection, string fieldArea, string? customGrade = null, string? customFieldArea = null, string? experimentVersion = null);
    ServiceResult<StudentJoinResultDto> JoinOrResume(string joinCode, string fullName, string gradeSection);
    StudentJoinResultDto? GetStudentState(int studentId);
    int GetMaxUnlockedTaskId(int studentId);
    bool IsTaskUnlockedForStudent(int studentId, int taskId);
    bool RecordTelemetry(int studentId, TelemetryEventDto telemetry);
}
