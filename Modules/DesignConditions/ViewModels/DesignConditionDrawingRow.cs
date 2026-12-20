using System.Globalization;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.ViewModels;

namespace KanbanForOne.Modules.DesignConditions.ViewModels;

public sealed class DesignConditionDrawingRow : ObservableObject
{
    private string _drawingSize = string.Empty;
    private string _drawingCountText = "1";

    public DesignConditionDrawingRow()
    {
    }

    public DesignConditionDrawingRow(string drawingSize, string drawingCountText)
    {
        _drawingSize = drawingSize;
        _drawingCountText = drawingCountText;
    }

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
}
