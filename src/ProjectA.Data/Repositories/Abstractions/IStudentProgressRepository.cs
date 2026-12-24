using ProjectA.Domain.Entities;

namespace ProjectA.Data.Repositories.Abstractions;

public interface IStudentProgressRepository
{
    IReadOnlyList<StudentTaskStat> GetByStudentId(int studentId);
    IReadOnlyList<StudentTaskStat> GetByClassroomId(int classroomId);
    IReadOnlyList<StudentTaskStat> GetAll();
    void RecordEvent(int studentId, int taskId, bool isCompleted, int attemptDelta, int syntaxErrorDelta, int logicErrorDelta, int hintDelta, int timeDeltaSeconds, DateTime utcNow, int videoWatchDeltaSeconds = 0, int videoSkipDelta = 0);
    void DeleteByStudentId(int studentId);
}
