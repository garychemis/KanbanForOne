using System.Globalization;
using KanbanForOne.Modules.DesignConditions.Models;

namespace KanbanForOne.Modules.DesignConditions.ViewModels;

public sealed class DrawingRecordEditorViewModel : DrawingSpecificationEditorViewModel
{
    private string _projectNumber;
    private string _discipline;
    private string _responsibility;

    public DrawingRecordEditorViewModel(DrawingRecord? original, IReadOnlyList<string> projects, IReadOnlyList<string> disciplines)
    {
        Source = original;
        Projects = projects;
        Disciplines = disciplines;
        _projectNumber = original?.ProjectNumber ?? string.Empty;
        _discipline = original?.Discipline ?? string.Empty;
        _responsibility = original?.Responsibility ?? DrawingRecord.Responsibilities[0];
        if (original is not null)
        {
            foreach (var spec in original.DrawingSpecifications)
            {
                var size = DesignConditionDrawingSizeCatalog.TryGetDefinition(spec.DrawingSize, out var definition)
                    ? definition.Name : string.Empty;
                DrawingRows.Add(new DesignConditionDrawingRow(size, spec.DrawingCount.ToString(CultureInfo.InvariantCulture)));
            }
        }
        if (DrawingRows.Count == 0) AddDrawingRow();
    }

    public DrawingRecord? Source { get; }
    public DrawingRecord? Result { get; private set; }
    public bool IsDeleteRequested { get; private set; }
    public string EditorTitle => Source is null ? "新增图纸量记录" : "编辑图纸量记录";
    public IReadOnlyList<string> Projects { get; }
    public IReadOnlyList<string> Disciplines { get; }
    public IReadOnlyList<string> Responsibilities => DrawingRecord.Responsibilities;

    public string ProjectNumber { get => _projectNumber; set => SetProperty(ref _projectNumber, value ?? string.Empty); }
    public string Discipline { get => _discipline; set => SetProperty(ref _discipline, value ?? string.Empty); }
    public string Responsibility { get => _responsibility; set => SetProperty(ref _responsibility, value ?? string.Empty); }

    public bool TrySave()
    {
        Result = null;
        IsDeleteRequested = false;
        var project = NormalizeProject(ProjectNumber);
        if (project.Length == 0) return Fail("请输入项目号。");
        if (string.IsNullOrWhiteSpace(Discipline)) return Fail("请输入专业。");
        if (!Responsibilities.Contains(Responsibility)) return Fail("请选择职责。");
        if (!TryBuildDrawings(out var specs, out _, out var error)) return Fail(error);

        ValidationMessage = string.Empty;
        Result = (Source ?? new DrawingRecord()) with
        {
            ProjectNumber = project,
            Discipline = Discipline.Trim(),
            Responsibility = Responsibility,
            DrawingSpecifications = specs,
            UpdatedAt = DateTime.Now
        };
        return true;
    }

    public bool RequestDelete()
    {
        if (Source is null) return false;
        Result = null;
        IsDeleteRequested = true;
        return true;
    }

    private bool Fail(string message)
    {
        ValidationMessage = message;
        return false;
    }
}
