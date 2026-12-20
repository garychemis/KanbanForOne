using System.IO;
using ClosedXML.Excel;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Modules.DesignConditions.Services;
using Spec = KanbanForOne.Modules.DesignConditions.Models.DesignConditionDrawingSpec;

namespace KanbanForOne.Tests;

public sealed class DrawingRecordExportTests
{
    [Fact]
    public void Summary_groups_by_project_discipline_and_role_in_natural_order()
    {
        var summary = DrawingRecordExportService.BuildSummary([
            Entry("P10", "HVAC", "设计", new Spec("A3", 4)),
            Entry("P2", "HVAC", "审定", new Spec("A1", 2)),
            Entry("P2", "HVAC", "审核", new Spec("A1", 3)),
            Entry("P2", "HVAC", "校核", new Spec("A1", 4)),
            Entry("P2", "仪表", "设计", new Spec("A1", 5)),
            Entry("P2", "HVAC", "设计", new Spec("A1+0.25", 2), new Spec("A4", 1)),
            Entry(" p 2 ", " hvac ", "设计", new Spec("A4", 3), new Spec("A0", 1))
        ]);

        Assert.Equal(6, summary.Count);
        Assert.Equal(new DrawingRecordSummary("P2", "HVAC", "设计", 2, 7, 5m,
            "A4 × 4 · A1+0.25 × 2 · A0 × 1"), summary[0]);
        Assert.Equal(new[] { "设计", "校核", "审核", "审定" }, summary.Take(4).Select(item => item.Responsibility));
        Assert.Equal("仪表", summary[4].Discipline);
        Assert.Equal("P10", summary[5].ProjectNumber);
    }

    [Fact]
    public void Summary_supports_multiple_records_whose_combined_sheet_count_exceeds_int_max()
    {
        var summary = Assert.Single(DrawingRecordExportService.BuildSummary([
            Entry("P1", "工艺", "校核", new Spec("A4", int.MaxValue)),
            Entry("P1", "工艺", "校核", new Spec("A4", 1))
        ]));
        Assert.Equal(2147483648L, summary.DrawingCount);
        Assert.Equal("A4 × 2147483648", summary.DrawingSummary);
        Assert.Equal(268435456m, summary.FoldedA1);
    }

    [Fact]
    public async Task Filtered_export_matches_summary_and_counts_each_size_only_once()
    {
        DrawingRecord[] all =
        [
            Entry("P2", "工艺", "设计", new Spec("A1", 3), new Spec("A4", 1)),
            Entry("P9", "工艺", "设计", new Spec("A0", 100)),
            Entry("P2", "工艺", "校核", new Spec("A0+0.5", 2)),
            Entry("P2", "工艺", "设计", new Spec("A1", 2))
        ];
        var filtered = all.Where(item => item.ProjectNumber == "P2").ToArray();
        await VerifyWorkbookAsync(filtered, workbook =>
        {
            Assert.Equal(2, workbook.Worksheets.Count);
            var summary = workbook.Worksheet("图纸量汇总");
            Assert.Equal("职责", summary.Cell(1, 3).GetString());
            Assert.Equal("设计", summary.Cell(2, 3).GetString());
            Assert.Equal(2, summary.Cell(2, 4).GetValue<int>());
            Assert.Equal(6, summary.Cell(2, 5).GetValue<int>());
            Assert.Equal(5.125m, summary.Cell(2, 6).GetValue<decimal>());
            Assert.Equal("A4 × 1 · A1 × 5", summary.Cell(2, 7).GetString());
            Assert.Equal("校核", summary.Cell(3, 3).GetString());
            Assert.Equal("总计", summary.Cell(4, 1).GetString());
            Assert.Equal(3, summary.Cell(4, 4).GetValue<int>());
            Assert.Equal(8, summary.Cell(4, 5).GetValue<int>());
            Assert.Equal(11.125m, summary.Cell(4, 6).GetValue<decimal>());
            Assert.Equal(3, summary.AutoFilter.Range!.LastRow().RowNumber());

            var details = workbook.Worksheet("图纸量明细");
            Assert.Equal(5, details.LastRowUsed()!.RowNumber());
            Assert.Equal("A4", details.Cell(3, 4).GetString());
            Assert.Equal(0.125m, details.Cell(3, 6).GetValue<decimal>());
            var rows = Enumerable.Range(2, 4);
            Assert.All(rows, row => Assert.Equal("P2", details.Cell(row, 1).GetString()));
            Assert.Equal(new[] { 1, 1, 2, 3 }, rows.Select(row => details.Cell(row, 7).GetValue<int>()));
            Assert.Equal(8, rows.Sum(row => details.Cell(row, 5).GetValue<int>()));
            Assert.Equal(11.125m, rows.Sum(row => details.Cell(row, 6).GetValue<decimal>()));
        });
    }

    [Fact]
    public async Task Empty_export_has_zero_total_and_no_detail_rows()
    {
        await VerifyWorkbookAsync([], workbook =>
        {
            var summary = workbook.Worksheet("图纸量汇总");
            Assert.Equal("总计", summary.Cell(2, 1).GetString());
            Assert.Equal(0m, summary.Cell(2, 6).GetValue<decimal>());
            Assert.Equal(1, workbook.Worksheet("图纸量明细").LastRowUsed()!.RowNumber());
        });
    }

    [Theory]
    [InlineData("未知图幅", 1)]
    [InlineData("A4", 0)]
    public async Task Export_rejects_invalid_records_before_writing(string drawingSize, int count)
    {
        var path = Path.Combine(Path.GetTempPath(), $"drawing-invalid-{Guid.NewGuid():N}.xlsx");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            new DrawingRecordExportService().ExportAsync(path, [Entry("P3", "仪表", "审核", new Spec(drawingSize, count))]));
        Assert.Contains("P3", error.Message);
        Assert.False(File.Exists(path));
    }

    private static DrawingRecord Entry(string project, string discipline, string role,
        params Spec[] sizes) => new()
    {
        ProjectNumber = project,
        Discipline = discipline,
        Responsibility = role,
        DrawingSpecifications = sizes
    };

    private static async Task VerifyWorkbookAsync(IReadOnlyList<DrawingRecord> entries, Action<XLWorkbook> verify)
    {
        var path = Path.Combine(Path.GetTempPath(), $"drawing-export-{Guid.NewGuid():N}.xlsx");
        try
        {
            await new DrawingRecordExportService().ExportAsync(path, entries);
            using var workbook = new XLWorkbook(path);
            verify(workbook);
        }
        finally { File.Delete(path); }
    }
}
