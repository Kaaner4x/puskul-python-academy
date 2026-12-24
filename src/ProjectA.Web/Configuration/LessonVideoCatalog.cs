using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace ProjectA.Web.Configuration;

public sealed record LessonVideoChapter(
    string Label,
    int StartSeconds,
    string TimestampLabel);

public sealed record LessonVideoInfo(
    string Key,
    string Version,
    string Title,
    string Summary,
    string DurationLabel,
    string? SourceUrl,
    string SourceKind, // "placeholder" | "mp4" | "youtube"
    bool AutoOpenOnEntry,
    IReadOnlyList<LessonVideoChapter>? Chapters = null);

public static partial class LessonVideoCatalog
{
    private static readonly IReadOnlyList<LessonVideoChapter> V2Chapters =
    [
        new("1. Sadece if", 0, "0:00"),
        new("2. if / else", 33, "0:33"),
        new("3. if / else if / else", 68, "1:08"),
        new("4. İç İçe if", 104, "1:44")
    ];

    public static LessonVideoInfo? GetVideoForTask(IConfiguration configuration, string experimentVersion, int taskId)
    {
        bool isV2 = string.Equals(experimentVersion, "V2", StringComparison.OrdinalIgnoreCase);

        if (isV2)
        {
            if (taskId > 4) return null;
            string? rawUrl = configuration["LessonVideos:V2:Combined"];
            return Build(
                key: "v2-combined",
                version: "V2",
                title: "Tüm Karar Yapıları (Tek Video)",
                summary: "if, if / else, if / else if / else ve iç içe if konularının tamamını tek videoda öğren!",
                durationLabel: "Eğitim Videosu",
                rawUrl: rawUrl,
                autoOpenOnEntry: taskId == 1,
                chapters: V2Chapters);
        }

        return taskId switch
        {
            1 => Build(
                key: "v1-task-1",
                version: "V1",
                title: "1. Özet Video: Sadece if",
                summary: "Bir koşul doğruysa altındaki girintili komut çalışır, yanlışsa atlanır.",
                durationLabel: "Özet Video 1/4",
                rawUrl: configuration["LessonVideos:V1:Task1"],
                autoOpenOnEntry: true),
            2 => Build(
                key: "v1-task-2",
                version: "V1",
                title: "2. Özet Video: if ve else",
                summary: "Koşul doğruysa if bloğu, yanlışsa else bloğu çalışır.",
                durationLabel: "Özet Video 2/4",
                rawUrl: configuration["LessonVideos:V1:Task2"],
                autoOpenOnEntry: true),
            3 => Build(
                key: "v1-task-3",
                version: "V1",
                title: "3. Özet Video: if, else if ve else",
                summary: "Koşullar sırayla kontrol edilir; ilk doğru olan yol seçilir.",
                durationLabel: "Özet Video 3/4",
                rawUrl: configuration["LessonVideos:V1:Task3"],
                autoOpenOnEntry: true),
            4 => Build(
                key: "v1-task-4",
                version: "V1",
                title: "4. Özet Video: İç İçe if",
                summary: "Dış if doğruysa içerideki if / else kararını da kontrol ederiz.",
                durationLabel: "Özet Video 4/4",
                rawUrl: configuration["LessonVideos:V1:Task4"],
                autoOpenOnEntry: true),
            _ => null
        };
    }

    private static LessonVideoInfo Build(
        string key,
        string version,
        string title,
        string summary,
        string durationLabel,
        string? rawUrl,
        bool autoOpenOnEntry,
        IReadOnlyList<LessonVideoChapter>? chapters = null)
    {
        string trimmed = (rawUrl ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return new LessonVideoInfo(key, version, title, summary, durationLabel, null, "placeholder", autoOpenOnEntry, chapters);
        }

        string? youtubeEmbed = TryNormalizeYouTubeEmbedUrl(trimmed);
        if (youtubeEmbed != null)
        {
            return new LessonVideoInfo(key, version, title, summary, durationLabel, youtubeEmbed, "youtube", autoOpenOnEntry, chapters);
        }

        return new LessonVideoInfo(key, version, title, summary, durationLabel, trimmed, "mp4", autoOpenOnEntry, chapters);
    }

    public static string? TryNormalizeYouTubeEmbedUrl(string url)
    {
        var match = YouTubeIdRegex().Match(url);
        if (!match.Success) return null;
        string id = match.Groups[1].Value;
        return $"https://www.youtube-nocookie.com/embed/{id}?rel=0";
    }

    [GeneratedRegex(@"(?:youtube\.com/(?:watch\?v=|embed/|shorts/)|youtu\.be/)([A-Za-z0-9_-]{11})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex YouTubeIdRegex();
}
