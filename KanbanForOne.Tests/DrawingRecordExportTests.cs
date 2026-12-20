using System.IO;
using ClosedXML.Excel;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Modules.DesignConditions.Services;
using Line = KanbanForOne.Modules.DesignConditions.Models.DrawingRecordLine;

namespace KanbanForOne.Tests;

public sealed class DrawingRecordExportTests
{
    [Fact]
    public void Summary_groups_by_year_descending_then_project_discipline_and_role_in_natural_order()
    {
        var summary = DrawingRecordExportService.BuildSummary([
            Entry("P2", "HVAC", "设计", new Line("A1", 8)) with { Year = 2025 },
            Entry("P10", "HVAC", "设计", new Line("A3", 4)),
            Entry("P2", "HVAC", "审定", new Line("A1", 2)),
            Entry("P2", "HVAC", "审核", new Line("A1", 3)),
            Entry("P2", "HVAC", "校核", new Line("A1", 4)),
            Entry("P2", "仪表", "设计", new Line("A1", 5)),
            Entry("P2", "HVAC", "设计", new Line("A1+0.25", 2), new Line("A4", 1)),
            Entry(" p 2 ", " hvac ", "设计", new Line("A4", 3), new Line("A0", 1))
        ]);

        Assert.Equal(7, summary.Count);
        Assert.Equal(new DrawingRecordSummary(2026, "P2", "HVAC", "设计", 2, 7, 5m,
            "A4 × 4 · A1+0.25 × 2 · A0 × 1"), summary[0]);
        Assert.Equal(new[] { "设计", "校核", "审核", "审定" }, summary.Take(4).Select(item => item.Responsibility));
        Assert.Equal("仪表", summary[4].Discipline);
        Assert.Equal("P10", summary[5].ProjectNumber);
        Assert.Equal(new DrawingRecordSummary(2025, "P2", "HVAC", "设计", 1, 8, 8m, "A1 × 8"), summary[6]);
    }

    [Fact]
    public void Summary_supports_multiple_records_whose_combined_sheet_count_exceeds_int_max()
    {
        var summary = Assert.Single(DrawingRecordExportService.BuildSummary([
            Entry("P1", "工艺", "校核", new Line("A4", int.MaxValue)),
            Entry("P1", "工艺", "校核", new Line("A4", 1))
        ]));
        Assert.Equal(2147483648L, summary.DrawingCount);
        Assert.Equal("A4 × 2147483648", summary.DrawingSummary);
        Assert.Equal(268435456m, summary.FoldedA1);
    }

    [Fact]
    public async Task Filtered_export_preserves_ordered_drawing_lines_and_combines_sizes_only_in_summary()
    {
        DrawingRecord[] all =
        [
            Entry("P2", "工艺", "设计",
                new Line("A1", 1, "泵房布置图", new DateTime(2025, 12, 31), new DateTime(2027, 1, 2)),
                new Line("A4", 1, "图纸目录"),
                new Line("A1", 2, "设备平面图", IssueDate: new DateTime(2026, 6, 8))),
            Entry("P9", "工艺", "设计", new Line("A0", 100)),
            Entry("P2", "工艺", "校核", new Line("A0+0.5", 2)),
            Entry("P2", "工艺", "设计", new Line("A1", 2, "流程图", new DateTime(2026, 5, 6)))
        ];
        var filtered = all.Where(item => item.ProjectNumber == "P2").ToArray();
        await VerifyWorkbookAsync(filtered, workbook =>
        {
            Assert.Equal(2, workbook.Worksheets.Count);
            var summary = workbook.Worksheet("图纸量汇总");
            Assert.Equal(new[] { "年份", "项目号", "专业", "职责", "记录数", "张数", "折A1张数", "图幅合计" },
                summary.Row(1).CellsUsed().Select(cell => cell.GetString()));
            Assert.Equal(2026, summary.Cell(2, 1).GetValue<int>());
            Assert.Equal("设计", summary.Cell(2, 4).GetString());
            Assert.Equal(2, summary.Cell(2, 5).GetValue<int>());
            Assert.Equal(6, summary.Cell(2, 6).GetValue<int>());
            Assert.Equal(5.125m, summary.Cell(2, 7).GetValue<decimal>());
            Assert.Equal("A4 × 1 · A1 × 5", summary.Cell(2, 8).GetString());
            Assert.Equal("校核", summary.Cell(3, 4).GetString());
            Assert.Equal("总计", summary.Cell(4, 1).GetString());
            Assert.Equal(3, summary.Cell(4, 5).GetValue<int>());
            Assert.Equal(8, summary.Cell(4, 6).GetValue<int>());
            Assert.Equal(11.125m, summary.Cell(4, 7).GetValue<decimal>());
            Assert.Equal(3, summary.AutoFilter.Range!.LastRow().RowNumber());

            var details = workbook.Worksheet("图纸量明细");
            Assert.Equal(new[] { "年份", "项目号", "专业", "职责", "图纸名称", "图幅", "张数", "折A1张数", "签字日期", "出图日期", "记录序号" },
                details.Row(1).CellsUsed().Select(cell => cell.GetString()));
            Assert.Equal(6, details.LastRowUsed()!.RowNumber());
            var rows = Enumerable.Range(2, 5);
            Assert.Equal(new[] { "泵房布置图", "图纸目录", "设备平面图", "", "流程图" },
                rows.Select(row => details.Cell(row, 5).GetString()));
            Assert.Equal(new[] { "A1", "A4", "A1", "A0+0.5", "A1" }, rows.Select(row => details.Cell(row, 6).GetString()));
            Assert.Equal(new[] { 1, 1, 2, 2, 2 }, rows.Select(row => details.Cell(row, 7).GetValue<int>()));
            Assert.Equal(new[] { 1m, 0.125m, 2m, 6m, 2m }, rows.Select(row => details.Cell(row, 8).GetValue<decimal>()));
            Assert.Equal(new DateTime(2025, 12, 31), details.Cell(2, 9).GetDateTime());
            Assert.Equal(new DateTime(2027, 1, 2), details.Cell(2, 10).GetDateTime());
            Assert.True(details.Cell(3, 9).IsEmpty());
            Assert.True(details.Cell(3, 10).IsEmpty());
            Assert.True(details.Cell(4, 9).IsEmpty());
            Assert.Equal(new DateTime(2026, 6, 8), details.Cell(4, 10).GetDateTime());
            Assert.True(details.Cell(5, 9).IsEmpty());
            Assert.True(details.Cell(5, 10).IsEmpty());
            Assert.Equal(new DateTime(2026, 5, 6), details.Cell(6, 9).GetDateTime());
            Assert.True(details.Cell(6, 10).IsEmpty());
            Assert.All(rows, row => Assert.Equal(2026, details.Cell(row, 1).GetValue<int>()));
            Assert.All(rows, row => Assert.Equal("P2", details.Cell(row, 2).GetString()));
            Assert.Equal(new[] { 1, 1, 1, 2, 3 }, rows.Select(row => details.Cell(row, 11).GetValue<int>()));
            Assert.Equal(8, rows.Sum(row => details.Cell(row, 7).GetValue<int>()));
            Assert.Equal(11.125m, rows.Sum(row => details.Cell(row, 8).GetValue<decimal>()));
        });
    }

    [Fact]
    public async Task Empty_export_has_zero_total_and_no_detail_rows()
    {
        await VerifyWorkbookAsync([], workbook =>
        {
            var summary = workbook.Worksheet("图纸量汇总");
            Assert.Equal("总计", summary.Cell(2, 1).GetString());
            Assert.Equal(0m, summary.Cell(2, 7).GetValue<decimal>());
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
            new DrawingRecordExportService().ExportAsync(path, [Entry("P3", "仪表", "审核", new Line(drawingSize, count))]));
        Assert.Contains("P3", error.Message);
        Assert.False(File.Exists(path));
    }

    private static DrawingRecord Entry(string project, string discipline, string role,
        params Line[] lines) => new()
    {
        Year = 2026,
        ProjectNumber = project,
        Discipline = discipline,
        Responsibility = role,
        DrawingSpecifications = lines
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
