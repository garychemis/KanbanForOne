using System.Globalization;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.ViewModels;

namespace KanbanForOne.Modules.DesignConditions.ViewModels;

public sealed class DesignConditionDrawingRow : ObservableObject
{
    private string _drawingSize = string.Empty;
    private string _drawingCountText = "1";
    private string _drawingName = string.Empty;
    private DateTime? _signedDate;
    private DateTime? _issueDate;

    public DesignConditionDrawingRow()
    {
    }

    public DesignConditionDrawingRow(string drawingSize, string drawingCountText)
    {
        _drawingSize = drawingSize;
        _drawingCountText = drawingCountText;
    }

    public string DrawingName { get => _drawingName; set => SetProperty(ref _drawingName, value ?? string.Empty); }
    public DateTime? SignedDate { get => _signedDate; set => SetProperty(ref _signedDate, value); }
    public DateTime? IssueDate { get => _issueDate; set => SetProperty(ref _issueDate, value); }

    public string DrawingSize
    {
        get => _drawingSize;
        set { if (SetProperty(ref _drawingSize, value ?? string.Empty)) OnPropertyChanged(nameof(FoldedA1)); }
    }

    public string DrawingCountText
    {
        get => _drawingCountText;
        set { if (SetProperty(ref _drawingCountText, value ?? string.Empty)) OnPropertyChanged(nameof(FoldedA1)); }
    }

    internal int? ParsedCount =>
        int.TryParse(DrawingCountText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0
            ? count : null;

    public decimal? FoldedA1 => DesignConditionDrawingSizeCatalog.TryGetDefinition(DrawingSize, out var definition)
        ? ParsedCount * definition.FoldedA1Factor : null;

    internal bool TryReadSpecification(out string size, out int count, out string error)
    {
        size = DrawingSize.Trim();
        count = ParsedCount ?? 0;
        if (size.Length == 0) error = "图幅不能为空。";
        else if (size.Contains(DesignConditionDrawingCodec.Separator)) error = "自定义图幅不能包含半角竖线 |。";
        else if (!DesignConditionDrawingSizeCatalog.TryGetDefinition(size, out var definition)) error = "请选择固定图幅。";
        else if (count == 0) error = "数量必须是大于 0 的整数。";
        else
        {
            size = definition.Name;
            error = string.Empty;
            return true;
        }
        return false;
    }
}
