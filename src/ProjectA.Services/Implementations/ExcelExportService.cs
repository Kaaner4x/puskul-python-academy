using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using ProjectA.Services.Abstractions;
using ProjectA.Services.DTOs;

namespace ProjectA.Services.Implementations;

public sealed class ExcelExportService : IExcelExportService
{
    public byte[] ExportResearchWorkbook(ResearchDashboardDto dashboard, bool anonymize = false)
    {
        var anonMap = anonymize
            ? dashboard.Students
                .Select((s, idx) => (s.StudentId, Alias: $"Katılımcı #{idx + 1:D3}"))
                .ToDictionary(x => x.StudentId, x => x.Alias)
            : null;

        var sheets = new List<(string Name, List<object?[]> Rows)>
        {
            ("Ogrenci_Kiyaslama", BuildStudentComparisonRows(dashboard, anonMap)),
            ("Versiyon_V1_V2", BuildGroupRows("Versiyon", dashboard.VersionGroups, dashboard.Overall)),
            ("Sinif_Gruplari", BuildGroupRows("Sınıf Grubu", dashboard.GradeGroups, dashboard.Overall)),
            ("Alan_Gruplari", BuildGroupRows("Alan Grubu", dashboard.FieldGroups, dashboard.Overall)),
            ("Gorev_Analizi", BuildTaskMetricRows(dashboard)),
            ("Gorev_Detaylari", BuildGranularTaskRows(dashboard, anonMap))
        };

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(zip, "[Content_Types].xml", BuildContentTypes(sheets.Count));
            WriteEntry(zip, "_rels/.rels", BuildRootRels());
            WriteEntry(zip, "xl/workbook.xml", BuildWorkbookXml(sheets.Select(s => s.Name).ToList()));
            WriteEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRels(sheets.Count));
            WriteEntry(zip, "xl/styles.xml", BuildStylesXml());

            for (int i = 0; i < sheets.Count; i++)
            {
                WriteEntry(zip, $"xl/worksheets/sheet{i + 1}.xml", BuildSheetXml(sheets[i].Rows));
            }
        }

        return ms.ToArray();
    }

    private static List<object?[]> BuildStudentComparisonRows(ResearchDashboardDto d, Dictionary<int, string>? anonMap)
    {
        var rows = new List<object?[]>
        {
            new object?[]
            {
                "Öğrenci ID", "Ad Soyad", "Versiyon", "Sınıf", "Alan",
                "Tamamlanan", "Toplam Görev", "Başarı %",
                "Öğrenme (G1-4) %", "Değerlendirme (G5-6) %",
                "Kendi Sınıf Ort %", "Sınıf Farkı %",
                "Genel Ort %", "Genel Farkı %",
                "Alan Ort %",
                "Toplam Deneme", "Sözdizimi Hatası", "Mantık Hatası", "İpucu", "Toplam Süre (sn)", "Video İzleme (sn)", "Video Atlama", "Son Aktivite (UTC)"
            }
        };

        foreach (var s in d.Students)
        {
            string displayName = anonMap != null && anonMap.TryGetValue(s.StudentId, out var alias) ? alias : s.FullName;
            rows.Add(new object?[]
            {
                s.StudentId, displayName, s.ExperimentVersion, s.GradeSection, s.FieldArea,
                s.CompletedCount, s.TotalTasks, s.ProgressPercent,
                s.LearningProgressPercent, s.TransferProgressPercent,
                s.GradeGroupAvgPercent, s.DeltaVsGradePercent,
                s.OverallAvgPercent, s.DeltaVsOverallPercent,
                s.FieldGroupAvgPercent,
                s.TotalAttempts, s.TotalSyntaxErrors, s.TotalLogicErrors, s.TotalHints, s.TotalTimeSeconds,
                s.TotalVideoWatchSeconds, s.TotalVideoSkips,
                s.LastActiveAtUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            });
        }
        return rows;
    }

    private static List<object?[]> BuildGroupRows(string headerTitle, IReadOnlyList<GroupComparisonDto> groups, GroupComparisonDto overall)
    {
        var rows = new List<object?[]>
        {
            new object?[]
            {
                headerTitle, "Öğrenci Sayısı", "Ort. Tamamlanan", "Ort. Başarı %",
                "SD (Başarı %)", "Medyan (Başarı %)", "Öğrenme (G1-4) %", "Değerlendirme (G5-6) %",
                "Ort. Deneme", "Ort. Sözdizimi Hatası", "Ort. Mantık Hatası", "Ort. İpucu", "Ort. Süre (sn)", "Ort. Video (sn)", "Ort. Video Atlama"
            }
        };

        foreach (var g in groups)
        {
            rows.Add(new object?[]
            {
                g.GroupName, g.StudentCount, g.AvgCompletedTasks, g.AvgProgressPercent,
                g.StdDevProgressPercent, g.MedianProgressPercent, g.AvgLearningProgressPercent, g.AvgTransferProgressPercent,
                g.AvgAttempts, g.AvgSyntaxErrors, g.AvgLogicErrors, g.AvgHints, g.AvgTimeSeconds, g.AvgVideoWatchSeconds, g.AvgVideoSkips
            });
        }

        rows.Add(new object?[]
        {
            overall.GroupName, overall.StudentCount, overall.AvgCompletedTasks, overall.AvgProgressPercent,
            overall.StdDevProgressPercent, overall.MedianProgressPercent, overall.AvgLearningProgressPercent, overall.AvgTransferProgressPercent,
            overall.AvgAttempts, overall.AvgSyntaxErrors, overall.AvgLogicErrors, overall.AvgHints, overall.AvgTimeSeconds, overall.AvgVideoWatchSeconds, overall.AvgVideoSkips
        });

        return rows;
    }

    private static List<object?[]> BuildTaskMetricRows(ResearchDashboardDto d)
    {
        var rows = new List<object?[]>
        {
            new object?[]
            {
                "Görev #", "Görev Adı", "Konu", "Tamamlayan Öğrenci", "Tamamlama %",
                "Ort. Deneme", "Ort. Hata", "Ort. İpucu", "Ort. Süre (sn)"
            }
        };

        foreach (var t in d.TaskMetrics)
        {
            rows.Add(new object?[]
            {
                t.TaskId, t.Title, t.Concept, t.CompletedStudents, t.CompletionRatePercent,
                t.AvgAttempts, t.AvgErrors, t.AvgHints, t.AvgTimeSeconds
            });
        }
        return rows;
    }

    private static List<object?[]> BuildGranularTaskRows(ResearchDashboardDto d, Dictionary<int, string>? anonMap)
    {
        var rows = new List<object?[]>
        {
            new object?[]
            {
                "Öğrenci ID", "Ad Soyad", "Sınıf", "Alan",
                "Görev #", "Görev Adı", "Tamamlandı", "Deneme", "Sözdizimi Hatası", "Mantık Hatası", "İpucu", "Süre (sn)",
                "Sınıf Ort. Deneme", "Genel Ort. Deneme", "Sınıf Ort. Süre (sn)", "Genel Ort. Süre (sn)"
            }
        };

        foreach (var st in d.Students)
        {
            if (!d.StudentTaskRows.TryGetValue(st.StudentId, out var taskRows)) continue;
            string displayName = anonMap != null && anonMap.TryGetValue(st.StudentId, out var alias) ? alias : st.FullName;
            foreach (var tr in taskRows)
            {
                rows.Add(new object?[]
                {
                    st.StudentId, displayName, st.GradeSection, st.FieldArea,
                    tr.TaskId, tr.Title, tr.IsCompleted ? 1 : 0, tr.AttemptCount,
                    tr.SyntaxErrorCount, tr.LogicErrorCount, tr.HintCount, tr.TimeSpentSeconds,
                    tr.GradeAvgAttempts, tr.OverallAvgAttempts, tr.GradeAvgTimeSeconds, tr.OverallAvgTimeSeconds
                });
            }
        }
        return rows;
    }

    private static void WriteEntry(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static string BuildContentTypes(int sheetCount)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">""");
        sb.Append("""<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>""");
        sb.Append("""<Default Extension="xml" ContentType="application/xml"/>""");
        sb.Append("""<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>""");
        sb.Append("""<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>""");
        for (int i = 1; i <= sheetCount; i++)
        {
            sb.Append($"""<Override PartName="/xl/worksheets/sheet{i}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""");
        }
        sb.Append("</Types>");
        return sb.ToString();
    }

    private static string BuildRootRels() => """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
        </Relationships>
        """;

    private static string BuildWorkbookXml(IReadOnlyList<string> sheetNames)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>""");
        for (int i = 0; i < sheetNames.Count; i++)
        {
            string safeName = SecurityElement.Escape(sheetNames[i]) ?? $"Sheet{i + 1}";
            sb.Append($"""<sheet name="{safeName}" sheetId="{i + 1}" r:id="rId{i + 1}"/>""");
        }
        sb.Append("</sheets></workbook>");
        return sb.ToString();
    }

    private static string BuildWorkbookRels(int sheetCount)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");
        for (int i = 1; i <= sheetCount; i++)
        {
            sb.Append($"""<Relationship Id="rId{i}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i}.xml"/>""");
        }
        sb.Append($"""<Relationship Id="rId{sheetCount + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>""");
        sb.Append("</Relationships>");
        return sb.ToString();
    }

    private static string BuildStylesXml() => """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <fonts count="2">
            <font><sz val="11"/><name val="Calibri"/></font>
            <font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Calibri"/></font>
          </fonts>
          <fills count="3">
            <fill><patternFill patternType="none"/></fill>
            <fill><patternFill patternType="gray125"/></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FF6A3A9A"/></patternFill></fill>
          </fills>
          <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
          <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
          <cellXfs count="2">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
            <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
          </cellXfs>
        </styleSheet>
        """;

    private static string BuildSheetXml(IReadOnlyList<object?[]> rows)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");

        for (int r = 0; r < rows.Count; r++)
        {
            int rowIndex = r + 1;
            int styleIdx = r == 0 ? 1 : 0;
            sb.Append($"""<row r="{rowIndex}">""");
            var row = rows[r];

            for (int c = 0; c < row.Length; c++)
            {
                string cellRef = $"{ColumnLetters(c)}{rowIndex}";
                object? val = row[c];
                if (val == null) continue;

                if (val is int iVal)
                {
                    sb.Append($"""<c r="{cellRef}" s="{styleIdx}"><v>{iVal.ToString(CultureInfo.InvariantCulture)}</v></c>""");
                }
                else if (val is double dVal)
                {
                    sb.Append($"""<c r="{cellRef}" s="{styleIdx}"><v>{dVal.ToString(CultureInfo.InvariantCulture)}</v></c>""");
                }
                else
                {
                    string safe = NeutralizeFormula(val.ToString() ?? string.Empty);
                    string escaped = SecurityElement.Escape(safe) ?? string.Empty;
                    sb.Append($"""<c r="{cellRef}" s="{styleIdx}" t="inlineStr"><is><t>{escaped}</t></is></c>""");
                }
            }
            sb.Append("</row>");
        }

        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    private static string NeutralizeFormula(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        string trimmed = value.TrimStart();
        if (trimmed.Length == 0) return value;
        char first = trimmed[0];
        bool startsDangerous = first == '=' || first == '+' || first == '-' || first == '@'
            || value[0] == '\t' || value[0] == '\r' || value[0] == '\n';
        return startsDangerous ? "'" + value : value;
    }

    private static string ColumnLetters(int zeroBasedIndex)
    {
        var sb = new StringBuilder();
        int n = zeroBasedIndex + 1;
        while (n > 0)
        {
            int rem = (n - 1) % 26;
            sb.Insert(0, (char)('A' + rem));
            n = (n - 1) / 26;
        }
        return sb.ToString();
    }
}
