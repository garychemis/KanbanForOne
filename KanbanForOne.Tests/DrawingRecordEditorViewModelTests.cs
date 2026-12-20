using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Modules.DesignConditions.ViewModels;

namespace KanbanForOne.Tests;

public sealed class DrawingRecordEditorViewModelTests
{
    [Fact]
    public void New_record_requires_project_discipline_and_a_supported_role()
    {
        var editor = new DrawingRecordEditorViewModel(null, ["P-100"], ["设备"]);
        Assert.Equal(new[] { "设计", "校核", "审核", "审定" }, editor.Responsibilities);
        Assert.Equal("设计", editor.Responsibility);
        Assert.False(editor.RequestDelete());
        Assert.False(editor.TrySave());
        Assert.Contains("项目号", editor.ValidationMessage);
        editor.ProjectNumber = " p - 100 ";
        Assert.False(editor.TrySave());
        Assert.Contains("专业", editor.ValidationMessage);
        editor.Discipline = " 设备 ";
        editor.Responsibility = "其他";
        Assert.False(editor.TrySave());
        Assert.Contains("职责", editor.ValidationMessage);
        Assert.Null(editor.Result);

        editor.DrawingRows[0].DrawingSize = "A1";
        foreach (var role in editor.Responsibilities)
        {
            editor.Responsibility = role;
            Assert.True(editor.TrySave());
            Assert.False(editor.HasValidationMessage);
            Assert.Equal("P-100", editor.Result!.ProjectNumber);
            Assert.Equal("设备", editor.Result.Discipline);
            Assert.Equal(role, editor.Result.Responsibility);
        }
    }

    [Fact]
    public void Live_totals_use_condition_factors_and_react_to_row_edits_and_removal()
    {
        var editor = new DrawingRecordEditorViewModel(null, [], []) { ProjectNumber = "P1", Discipline = "配管" };
        Assert.Equal(DesignConditionDrawingSizeCatalog.Names, editor.DrawingSizes);
        var first = Assert.Single(editor.DrawingRows);
        Assert.Equal("1", first.DrawingCountText);
        Assert.Same(first, editor.AddDrawingRow());
        Assert.Null(first.FoldedA1);
        Assert.Equal(0, editor.TotalDrawingCount);
        Assert.False(editor.TrySave());
        Assert.Contains("图幅", editor.ValidationMessage);
        first.DrawingSize = "A4";
        first.DrawingCountText = "3";
        Assert.Equal(.375m, first.FoldedA1);
        var second = editor.AddDrawingRow();
        second.DrawingSize = "A0+0.25";
        var changed = new List<string?>();
        editor.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        second.DrawingCountText = "2";
        Assert.Contains(nameof(editor.TotalFoldedA1), changed);
        Assert.Contains(nameof(editor.TotalDrawingCount), changed);
        Assert.Equal(5, editor.TotalDrawingCount);
        Assert.Equal(5.375m, editor.TotalFoldedA1);
        Assert.True(editor.TrySave());
        Assert.Equal(editor.TotalFoldedA1, editor.Result!.FoldedA1);

        editor.RemoveDrawingRowCommand.Execute(second);
        Assert.Equal(.375m, editor.TotalFoldedA1);
        editor.RemoveDrawingRowCommand.Execute(first);
        Assert.Empty(Assert.Single(editor.DrawingRows).DrawingSize);
        Assert.Equal(0, editor.TotalDrawingCount);
        Assert.Equal(0m, editor.TotalFoldedA1);
        Assert.Equal(5, editor.Result.DrawingCount);
    }

    [Theory]
    [InlineData("A2", "0", "大于 0")]
    [InlineData("A2", "-1", "大于 0")]
    [InlineData("A2", "1.5", "大于 0")]
    [InlineData("未知", "1", "固定图幅")]
    [InlineData("a1", "1", "重复")]
    [InlineData("A2", "2147483647", "超过")]
    public void Invalid_rows_cannot_be_saved(string size, string count, string message)
    {
        var editor = new DrawingRecordEditorViewModel(null, [], []) { ProjectNumber = "P1", Discipline = "工艺" };
        editor.DrawingRows[0].DrawingSize = "A1";
        var row = editor.AddDrawingRow();
        row.DrawingSize = size;
        row.DrawingCountText = count;
        Assert.False(editor.TrySave());
        Assert.Contains(message, editor.ValidationMessage);
        Assert.Null(editor.Result);
    }

    [Fact]
    public void Editing_preserves_identity_and_never_mutates_the_source()
    {
        var original = new DrawingRecord
        {
            ProjectNumber = "P1", Discipline = "设备", Responsibility = "审定",
            DrawingSpecifications = [new("A0", 2), new("A3", 4)],
            CreatedAt = new DateTime(2026, 1, 1)
        };
        var editor = new DrawingRecordEditorViewModel(original, [], []);
        Assert.Equal("审定", editor.Responsibility);
        Assert.Equal(5m, editor.TotalFoldedA1);
        editor.DrawingRows[0].DrawingCountText = "3";
        editor.Responsibility = "校核";
        Assert.True(editor.TrySave());
        Assert.Equal(original.Id, editor.Result!.Id);
        Assert.Equal(original.CreatedAt, editor.Result.CreatedAt);
        Assert.Equal("校核", editor.Result.Responsibility);
        Assert.Equal(7m, editor.Result.FoldedA1);
        Assert.Equal("审定", original.Responsibility);
        Assert.Equal(5m, original.FoldedA1);

        Assert.True(editor.RequestDelete());
        Assert.True(editor.IsDeleteRequested);
        Assert.Null(editor.Result);
    }
}
