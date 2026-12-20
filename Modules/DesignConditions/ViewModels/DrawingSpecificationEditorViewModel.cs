using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Services;
using KanbanForOne.ViewModels;

namespace KanbanForOne.Modules.DesignConditions.ViewModels;

/// <summary>两类设计条件和图纸量记录共用的多图幅录入、折算与校验。</summary>
public abstract class DrawingSpecificationEditorViewModel : ObservableObject
{
    private string _validationMessage = string.Empty;

    protected DrawingSpecificationEditorViewModel()
    {
        AddDrawingRowCommand = new RelayCommand(() => AddDrawingRow());
        RemoveDrawingRowCommand = new RelayCommand(RemoveDrawingRow);
        DrawingRows.CollectionChanged += OnDrawingRowsChanged;
    }

    public IReadOnlyList<string> DrawingSizes => DesignConditionDrawingSizeCatalog.Names;
    public ObservableCollection<DesignConditionDrawingRow> DrawingRows { get; } = new();
    public RelayCommand AddDrawingRowCommand { get; }
    public RelayCommand RemoveDrawingRowCommand { get; }
    public int DrawingSpecificationCount => DrawingRows.Count(row => !string.IsNullOrWhiteSpace(row.DrawingSize));
    public long TotalDrawingCount => DrawingRows.Where(row => !string.IsNullOrWhiteSpace(row.DrawingSize))
        .Sum(row => row.ParsedCount ?? 0L);
    public decimal TotalFoldedA1 => DrawingRows.Sum(row => row.FoldedA1 ?? 0m);

    public string ValidationMessage
    {
        get => _validationMessage;
        protected set { if (SetProperty(ref _validationMessage, value)) OnPropertyChanged(nameof(HasValidationMessage)); }
    }
    public bool HasValidationMessage => ValidationMessage.Length > 0;

    public DesignConditionDrawingRow AddDrawingRow()
    {
        var existingBlank = DrawingRows.LastOrDefault(item => string.IsNullOrWhiteSpace(item.DrawingSize));
        if (existingBlank is not null) return existingBlank;
        var row = new DesignConditionDrawingRow();
        DrawingRows.Add(row);
        return row;
    }

    protected bool TryBuildDrawings(out IReadOnlyList<DesignConditionDrawingSpec> specifications,
        out DesignConditionDrawingStorage storage, out string errorMessage)
    {
        specifications = [];
        storage = new DesignConditionDrawingStorage(string.Empty, string.Empty, 0);
        var rows = DrawingRows.Where(item =>
            !string.IsNullOrWhiteSpace(item.DrawingSize) || !string.IsNullOrWhiteSpace(item.DrawingCountText)).ToArray();
        if (rows.Length == 0)
        {
            errorMessage = "请至少添加一种图幅。";
            return false;
        }

        var items = new List<DesignConditionDrawingSpec>(rows.Length);
        for (var index = 0; index < rows.Length; index++)
        {
            var size = rows[index].DrawingSize.Trim();
            if (size.Length == 0)
            {
                errorMessage = $"第 {index + 1} 行：图幅不能为空。";
                return false;
            }
            if (size.Contains(DesignConditionDrawingCodec.Separator))
            {
                errorMessage = $"第 {index + 1} 行：自定义图幅不能包含半角竖线 |。";
                return false;
            }
            if (!DesignConditionDrawingSizeCatalog.TryGetDefinition(size, out var definition))
            {
                errorMessage = $"第 {index + 1} 行：请选择固定图幅。";
                return false;
            }
            if (rows[index].ParsedCount is not { } count)
            {
                errorMessage = $"第 {index + 1} 行：数量必须是大于 0 的整数。";
                return false;
            }
            items.Add(new DesignConditionDrawingSpec(definition.Name, count));
        }

        if (!DesignConditionDrawingCodec.TrySerialize(items, out storage, out errorMessage))
        {
            return false;
        }
        specifications = items;
        return true;
    }

    private void RemoveDrawingRow(object? parameter)
    {
        if (parameter is not DesignConditionDrawingRow row || !DrawingRows.Remove(row)) return;
        if (DrawingRows.Count == 0) DrawingRows.Add(new DesignConditionDrawingRow());
    }

    private void OnDrawingRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (DesignConditionDrawingRow row in e.OldItems) row.PropertyChanged -= OnDrawingRowPropertyChanged;
        }
        if (e.NewItems is not null)
        {
            foreach (DesignConditionDrawingRow row in e.NewItems) row.PropertyChanged += OnDrawingRowPropertyChanged;
        }
        RefreshDrawingStatistics();
    }

    private void OnDrawingRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DesignConditionDrawingRow.FoldedA1)) RefreshDrawingStatistics();
    }

    private void RefreshDrawingStatistics()
    {
        OnPropertyChanged(nameof(DrawingSpecificationCount));
        OnPropertyChanged(nameof(TotalDrawingCount));
        OnPropertyChanged(nameof(TotalFoldedA1));
    }

    public static string NormalizeProject(string value) => WorkHourValueConverter.NormalizeProjectNumber(value);
}
