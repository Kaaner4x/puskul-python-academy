using ProjectA.Domain.Entities;
using ProjectA.Data.Repositories.Abstractions;

namespace ProjectA.Data.Repositories.InMemory;

public sealed class InMemoryPythonTaskRepository : IPythonTaskRepository
{
    private readonly IReadOnlyList<PythonTask> _tasks;
    private readonly Dictionary<int, PythonTask> _tasksById;
    private readonly Dictionary<string, PythonTask> _tasksBySlug;

    public InMemoryPythonTaskRepository()
    {
        var list = new List<PythonTask>
        {
            Create(1, "sadece-if", 1, "Karar Yapıları", "Sadece if", "🔮 if", "🧭",
                "Verilen if koşulunun Doğru mu Yanlış mı olduğunu işaretle.",
                ""),
            Create(2, "if-else", 1, "Karar Yapıları", "if ve else", "⚖️ if / else", "⚖️",
                "Bundan sonra Püskül'ün gideceği yolu (Sol Yol / Sağ Yol) seçeceksin: koşul doğruysa if yolunu, yanlışsa else yolunu seç.",
                ""),
            Create(3, "if-else-if-else", 1, "Karar Yapıları", "if, else if ve else", "🔮 if / else if / else", "🔮",
                "Üç yoldan hangisine sapacağını sırayla kontrol edip seç.",
                ""),
            Create(4, "ic-ice-if", 1, "Karar Yapıları", "İç İçe if", "🔀 İç İçe if", "🔀",
                "Önce dış koşulu, sonra iç koşulu takip edip yolu seç.",
                ""),
            Create(5, "karma-degerlendirme-1", 2, "Karma Değerlendirme", "Karma Değerlendirme I", "🧩 Karma Test I", "🧩",
                "Öğrendiğin tüm if yapılarını kullanarak doğru yolu seç.",
                ""),
            Create(6, "karma-degerlendirme-2", 2, "Karma Değerlendirme", "Karma Değerlendirme II", "🏆 Karma Test II", "🏆",
                "Final sorularını adım adım incele ve Püskül'ü bayrağa ulaştır.",
                "")
        };

        for (int i = 0; i < list.Count; i++)
        {
            list[i].PreviousId = i > 0 ? list[i - 1].Id : 0;
            list[i].NextId = i < list.Count - 1 ? list[i + 1].Id : 0;
            list[i].PreviousSlug = i > 0 ? list[i - 1].Slug : string.Empty;
            list[i].NextSlug = i < list.Count - 1 ? list[i + 1].Slug : string.Empty;
        }

        _tasks = list;
        _tasksById = list.ToDictionary(t => t.Id);
        _tasksBySlug = list.ToDictionary(t => t.Slug, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<PythonTask> GetAllTasks() => _tasks;

    public IReadOnlyList<PythonTask> GetTasksByChapter(int chapterId) =>
        _tasks.Where(t => t.ChapterId == chapterId).ToList();

    public PythonTask? GetTaskById(int id) =>
        _tasksById.TryGetValue(id, out var task) ? task : null;

    public PythonTask? GetTaskBySlug(string slug) =>
        !string.IsNullOrWhiteSpace(slug) && _tasksBySlug.TryGetValue(slug.Trim(), out var task) ? task : null;

    public int GetTotalTaskCount() => _tasks.Count;

    private static PythonTask Create(
        int id,
        string slug,
        int chapterId,
        string chapterTitle,
        string title,
        string concept,
        string icon,
        string instruction,
        string hint) => new()
    {
        Id = id,
        Slug = slug,
        ChapterId = chapterId,
        ChapterTitle = chapterTitle,
        Title = title,
        Concept = concept,
        Icon = icon,
        Instruction = instruction,
        Hint = hint
    };
}
