using System.Globalization;
using KanbanForOne.Modules.DesignConditions.Models;

namespace KanbanForOne.Modules.DesignConditions.ViewModels;

public sealed class DrawingRecordEditorViewModel : DrawingSpecificationEditorViewModel
{
    private string _year;
    private string _projectNumber;
    private string _discipline;
    private string _responsibility;

    public DrawingRecordEditorViewModel(DrawingRecord? original, IReadOnlyList<string> projects, IReadOnlyList<string> disciplines)
        : base(reuseIncompleteRow: false)
    {
        Source = original;
        Projects = projects;
        Disciplines = disciplines;
        var currentYear = DateTime.Today.Year;
        _year = (original?.Year ?? currentYear).ToString(CultureInfo.InvariantCulture);
        YearOptions = Enumerable.Range(currentYear - 10, 13).Append(original?.Year ?? currentYear)
            .Distinct().OrderDescending().Select(year => year.ToString(CultureInfo.InvariantCulture)).ToArray();
        _projectNumber = original?.ProjectNumber ?? string.Empty;
        _discipline = original?.Discipline ?? string.Empty;
        _responsibility = original?.Responsibility ?? DrawingRecord.Responsibilities[0];
        if (original is not null)
        {
            foreach (var spec in original.DrawingSpecifications)
            {
                var size = DesignConditionDrawingSizeCatalog.TryGetDefinition(spec.DrawingSize, out var definition)
                    ? definition.Name : string.Empty;
                DrawingRows.Add(new DesignConditionDrawingRow(size, spec.DrawingCount.ToString(CultureInfo.InvariantCulture))
                {
                    DrawingName = spec.DrawingName,
                    SignedDate = spec.SignedDate,
                    IssueDate = spec.IssueDate
                });
            }
        }
        if (DrawingRows.Count == 0) AddDrawingRow();
    }

    public DrawingRecord? Source { get; }
    public DrawingRecord? Result { get; private set; }
    public bool IsDeleteRequested { get; private set; }
    public string EditorTitle => Source is null ? "新增图纸量记录" : "编辑图纸量记录";
    public IReadOnlyList<string> YearOptions { get; }
    public IReadOnlyList<string> Projects { get; }
    public IReadOnlyList<string> Disciplines { get; }
    public IReadOnlyList<string> Responsibilities => DrawingRecord.Responsibilities;

    public string Year { get => _year; set => SetProperty(ref _year, value ?? string.Empty); }
    public string ProjectNumber { get => _projectNumber; set => SetProperty(ref _projectNumber, value ?? string.Empty); }
    public string Discipline { get => _discipline; set => SetProperty(ref _discipline, value ?? string.Empty); }
    public string Responsibility { get => _responsibility; set => SetProperty(ref _responsibility, value ?? string.Empty); }

    public bool TrySave()
    {
        Result = null;
        IsDeleteRequested = false;
        if (!int.TryParse(Year.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var year) || year is < 1 or > 9999)
            return Fail("请输入有效的统计年份。");
        var project = NormalizeProject(ProjectNumber);
        if (project.Length == 0) return Fail("请输入项目号。");
        if (string.IsNullOrWhiteSpace(Discipline)) return Fail("请输入专业。");
        if (!Responsibilities.Contains(Responsibility)) return Fail("请选择职责。");
        var lines = new List<DrawingRecordLine>(DrawingRows.Count);
        for (var index = 0; index < DrawingRows.Count; index++)
        {
            var row = DrawingRows[index];
            if (!row.TryReadSpecification(out var size, out var count, out var error))
                return Fail($"第 {index + 1} 行：{error}");
            lines.Add(new DrawingRecordLine(size, count, row.DrawingName.Trim(), row.SignedDate?.Date, row.IssueDate?.Date));
        }

        var record = (Source ?? new DrawingRecord()) with
        {
            Year = year,
            ProjectNumber = project,
            Discipline = Discipline.Trim(),
            Responsibility = Responsibility,
            DrawingSpecifications = lines,
            UpdatedAt = DateTime.Now
        };
        if (!record.TryValidate(out var validationError)) return Fail(validationError);
        ValidationMessage = string.Empty;
        Result = record;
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
