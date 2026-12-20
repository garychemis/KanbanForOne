using System.IO;
using ClosedXML.Excel;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Services;

namespace KanbanForOne.Modules.DesignConditions.Services;

public sealed class DrawingRecordExportService
{
    private static readonly Dictionary<string, int> RoleOrder = DrawingRecord.Responsibilities
        .Select((role, index) => (role, index)).ToDictionary(item => item.role, item => item.index);

    public static IReadOnlyList<DrawingRecordSummary> BuildSummary(IReadOnlyList<DrawingRecord> entries) =>
        entries.GroupBy(item => (
                item.Year,
                ProjectNumber: WorkHourValueConverter.NormalizeProjectNumber(item.ProjectNumber),
                Discipline: item.Discipline.Trim().ToUpperInvariant(),
                item.Responsibility))
            .OrderByDescending(group => group.Key.Year)
            .ThenBy(group => group.Key.ProjectNumber, ProjectNumberComparer.Instance)
            .ThenBy(group => group.Key.Discipline, StringComparer.Ordinal)
            .ThenBy(group => RoleOrder[group.Key.Responsibility])
            .Select(group => new DrawingRecordSummary(
                group.Key.Year, group.Key.ProjectNumber, group.First().Discipline.Trim(), group.Key.Responsibility,
                group.Count(), group.Sum(item => (long)item.DrawingCount), group.Sum(item => item.FoldedA1),
                SummarizeSizes(group)))
            .ToArray();

    private static string SummarizeSizes(IEnumerable<DrawingRecord> entries)
    {
        var counts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in entries.SelectMany(item => item.DrawingSpecifications))
        {
            var size = line.DrawingSize.Trim();
            counts[size] = counts.GetValueOrDefault(size) + line.DrawingCount;
        }
        return string.Join(" · ", DesignConditionDrawingSizeCatalog.Names
            .Where(counts.ContainsKey).Select(size => $"{size} × {counts[size]}"));
    }

    public Task ExportAsync(string filePath, IReadOnlyList<DrawingRecord> entries)
    {
        var snapshot = entries.ToArray();
        return Task.Run(() =>
        {
            foreach (var entry in snapshot)
            {
                if (!entry.TryValidate(out var error))
                    throw new InvalidDataException($"{entry.ProjectNumber} / {entry.Discipline} / {entry.Responsibility}：{error}");
            }

            using var workbook = new XLWorkbook();
            WriteSummary(workbook.Worksheets.Add("图纸量汇总"), BuildSummary(snapshot));
            WriteDetails(workbook.Worksheets.Add("图纸量明细"), snapshot);
            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            workbook.SaveAs(filePath);
        });
    }

    private static void WriteSummary(IXLWorksheet sheet, IReadOnlyList<DrawingRecordSummary> summaries)
    {
        var row = 2;
        foreach (var item in summaries)
        {
            sheet.Cell(row, 1).Value = item.Year;
            sheet.Cell(row, 2).Value = item.ProjectNumber;
            sheet.Cell(row, 3).Value = item.Discipline;
            sheet.Cell(row, 4).Value = item.Responsibility;
            sheet.Cell(row, 5).Value = item.RecordCount;
            sheet.Cell(row, 6).Value = item.DrawingCount;
            sheet.Cell(row, 7).Value = item.FoldedA1;
            sheet.Cell(row, 8).Value = item.DrawingSummary;
            row++;
        }
        sheet.Cell(row, 1).Value = "总计";
        sheet.Cell(row, 5).Value = summaries.Sum(item => item.RecordCount);
        sheet.Cell(row, 6).Value = summaries.Sum(item => item.DrawingCount);
        sheet.Cell(row, 7).Value = summaries.Sum(item => item.FoldedA1);
        var total = sheet.Range(row, 1, row, 8);
        total.Style.Font.Bold = true;
        total.Style.Fill.BackgroundColor = XLColor.FromHtml("#EFF4FC");
        FormatSheet(sheet, ["年份", "项目号", "专业", "职责", "记录数", "张数", "折A1张数", "图幅合计"], row - 1, foldedColumn: 7);
        sheet.Column(8).Width = Math.Clamp(sheet.Column(8).Width, 28, 58);
        sheet.Column(8).Style.Alignment.WrapText = true;
    }

    private static void WriteDetails(IXLWorksheet sheet, IReadOnlyList<DrawingRecord> entries)
    {
        var row = 2;
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var project = WorkHourValueConverter.NormalizeProjectNumber(entry.ProjectNumber);
            var discipline = entry.Discipline.Trim();
            // 同一记录的图纸共享记录序号，明细按录入顺序逐行输出，同图幅也不合并。
            foreach (var line in entry.DrawingSpecifications)
            {
                if (!DesignConditionDrawingSizeCatalog.TryGetDefinition(line.DrawingSize, out var size))
                    throw new InvalidDataException($"图幅“{line.DrawingSize}”无法计算折 A1。");
                sheet.Cell(row, 1).Value = entry.Year;
                sheet.Cell(row, 2).Value = project;
                sheet.Cell(row, 3).Value = discipline;
                sheet.Cell(row, 4).Value = entry.Responsibility;
                sheet.Cell(row, 5).Value = line.DrawingName;
                sheet.Cell(row, 6).Value = size.Name;
                sheet.Cell(row, 7).Value = line.DrawingCount;
                sheet.Cell(row, 8).Value = line.FoldedA1;
                if (line.SignedDate is { } signed) sheet.Cell(row, 9).Value = signed.Date;
                if (line.IssueDate is { } issued) sheet.Cell(row, 10).Value = issued.Date;
                sheet.Cell(row, 11).Value = index + 1;
                row++;
            }
        }
        sheet.Columns(9, 10).Style.DateFormat.Format = "yyyy.MM.dd";
        FormatSheet(sheet, ["年份", "项目号", "专业", "职责", "图纸名称", "图幅", "张数", "折A1张数", "签字日期", "出图日期", "记录序号"],
            row - 1, foldedColumn: 8);
        sheet.Column(5).Width = Math.Clamp(sheet.Column(5).Width, 26, 52);
        sheet.Column(5).Style.Alignment.WrapText = true;
    }

    private static void FormatSheet(IXLWorksheet sheet, string[] headers, int lastDataRow, int foldedColumn)
    {
        for (var index = 0; index < headers.Length; index++)
            sheet.Cell(1, index + 1).Value = headers[index];
        var header = sheet.Range(1, 1, 1, headers.Length);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.FromHtml("#274775");
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#E0ECFB");
        header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Row(1).Height = 24;
        sheet.SheetView.FreezeRows(1);
        sheet.Range(1, 1, lastDataRow, headers.Length).SetAutoFilter();
        sheet.Column(foldedColumn).Style.NumberFormat.Format = "0.###";
        sheet.Columns().AdjustToContents();
        for (var index = 1; index <= headers.Length; index++)
        {
            var column = sheet.Column(index);
            column.Width = Math.Max(column.Width, index == 2 || index == foldedColumn ? 18 : 14);
        }
    }
}
