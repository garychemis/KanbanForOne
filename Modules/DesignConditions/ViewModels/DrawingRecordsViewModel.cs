using System.Globalization;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Modules.DesignConditions.Repositories;
using KanbanForOne.Modules.DesignConditions.Services;
using KanbanForOne.Services;
using KanbanForOne.ViewModels;

namespace KanbanForOne.Modules.DesignConditions.ViewModels;

/// <summary>图纸量有自己的记录、筛选和汇总，不参与条件收发或日历。</summary>
public sealed class DrawingRecordsViewModel : ObservableObject
{
    private readonly DrawingRecordRepository _repository;
    private readonly DrawingRecordExportService _export;
    private readonly DesignConditionOperationCoordinator _operations;
    private readonly DesignConditionOptionRepository _options;
    private readonly NotificationService _notifications;
    private readonly IDialogService _dialogs;
    private readonly IFilePickerService _files;
    private readonly IReadOnlyList<DesignConditionEntry> _conditions;
    private IReadOnlyList<DrawingRecord> _all = [];
    private int _version;
    private bool _ready;
    private bool _refreshingOptions;
    private string _selectedYear = "";
    private string _selectedProject = "";
    private string _selectedDiscipline = "";
    private string _selectedResponsibility = "";
    private string _keyword = "";
    private bool _showSummary;

    internal DrawingRecordsViewModel(DrawingRecordRepository repository, DrawingRecordExportService export,
        DesignConditionOperationCoordinator operations, DesignConditionOptionRepository options,
        NotificationService notifications, IDialogService dialogs, IFilePickerService files,
        IReadOnlyList<DesignConditionEntry> conditions)
    {
        _repository = repository;
        _export = export;
        _operations = operations;
        _options = options;
        _notifications = notifications;
        _dialogs = dialogs;
        _files = files;
        _conditions = conditions;
        NewCommand = new RelayCommand(() => EditAsync(null), _ => _ready);
        OpenCommand = new RelayCommand(item => EditAsync((DrawingRecord)item!), item => _ready && item is DrawingRecord);
        ExportCommand = new RelayCommand(ExportAsync, _ => _ready && HasEntries);
        SetViewCommand = new RelayCommand(mode => ShowSummary = Equals(mode, "Summary"));
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        RetryCommand = new RelayCommand(ReloadAsync);
    }

    public RelayCommand NewCommand { get; }
    public RelayCommand OpenCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }
    public RelayCommand SetViewCommand { get; }
    public RelayCommand RetryCommand { get; }
    public string CurrentArchiveDescription => "按年份、项目号、专业和职责汇总图纸量，自动换算折 A1 张数。";
    public string NewRecordLabel => "新增图纸量记录";
    public string ExportLabel => "导出当前筛选范围内的图纸量汇总和明细";
    public string ErrorMessage { get; private set; } = "";
    public bool HasError => ErrorMessage.Length > 0;
    public int RecordCount => _all.Count;
    public IReadOnlyList<DrawingRecord> Entries { get; private set; } = [];
    public IReadOnlyList<DrawingRecordSummary> SummaryItems { get; private set; } = [];
    public IEnumerable<object> TableRows => ShowSummary ? SummaryItems : Entries;
    public IReadOnlyList<string> YearOptions { get; private set; } = [];
    public IReadOnlyList<string> ProjectOptions { get; private set; } = [];
    public IReadOnlyList<string> DisciplineOptions { get; private set; } = [];
    public IReadOnlyList<string> ResponsibilityOptions { get; } = ["", .. DrawingRecord.Responsibilities];
    public int TotalRecordCount => Entries.Count;
    public long TotalDrawingCount { get; private set; }
    public decimal TotalFoldedA1 { get; private set; }
    public bool HasEntries => Entries.Count != 0;
    public bool HasActiveFilters => SelectedYear.Length > 0 || SelectedProject.Length > 0 || SelectedDiscipline.Length > 0 ||
        SelectedResponsibility.Length > 0 || !string.IsNullOrWhiteSpace(Keyword);
    public string SelectedYear { get => _selectedYear; set => SetFilter(ref _selectedYear, value); }
    public string SelectedProject { get => _selectedProject; set => SetFilter(ref _selectedProject, value); }
    public string SelectedDiscipline { get => _selectedDiscipline; set => SetFilter(ref _selectedDiscipline, value); }
    public string SelectedResponsibility { get => _selectedResponsibility; set => SetFilter(ref _selectedResponsibility, value); }
    public string Keyword { get => _keyword; set => SetFilter(ref _keyword, value); }
    public string EmptyTitle => HasActiveFilters ? "没有匹配的图纸量记录" : "暂无图纸量记录";
    public string EmptyActionLabel => HasActiveFilters ? "清除筛选" : NewRecordLabel;
    public RelayCommand EmptyAction => HasActiveFilters ? ClearFiltersCommand : NewCommand;
    public bool ShowList => !ShowSummary;
    public bool ShowSummary
    {
        get => _showSummary;
        private set
        {
            if (!SetProperty(ref _showSummary, value)) return;
            OnPropertyChanged(nameof(ShowList));
            OnPropertyChanged(nameof(TableRows));
        }
    }

    internal void Reset()
    {
        _version++;
        _selectedYear = _selectedProject = _selectedDiscipline = _selectedResponsibility = _keyword = "";
        SetRecords([], false);
        OnPropertyChanged(nameof(Keyword));
        OnPropertyChanged(nameof(SelectedResponsibility));
    }

    internal async Task ReloadAsync()
    {
        var version = ++_version;
        SetReady(false);
        try
        {
            var records = await _repository.GetAllAsync();
            if (version == _version) SetRecords(records, true);
        }
        catch (Exception ex)
        {
            if (version == _version) SetRecords([], false, ex.Message);
        }
    }

    private void SetReady(bool value)
    {
        _ready = value;
        NewCommand.RaiseCanExecuteChanged();
        OpenCommand.RaiseCanExecuteChanged();
        ExportCommand.RaiseCanExecuteChanged();
    }

    private void SetRecords(IReadOnlyList<DrawingRecord> records, bool ready, string error = "")
    {
        _all = records;
        ErrorMessage = error;
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(RecordCount));
        _refreshingOptions = true;
        try
        {
            var years = records.Select(item => item.Year);
            if (int.TryParse(SelectedYear, CultureInfo.InvariantCulture, out var selectedYear)) years = years.Append(selectedYear);
            YearOptions = ["", .. years.Distinct().OrderDescending().Select(year => year.ToString(CultureInfo.InvariantCulture))];
            ProjectOptions = records.Select(item => item.ProjectNumber).Append(SelectedProject).Append("")
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value, ProjectNumberComparer.Instance).ToArray();
            DisciplineOptions = records.Select(item => item.Discipline).Append(SelectedDiscipline).Append("")
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value).ToArray();
            OnPropertyChanged(nameof(YearOptions));
            OnPropertyChanged(nameof(ProjectOptions));
            OnPropertyChanged(nameof(DisciplineOptions));
        }
        finally { _refreshingOptions = false; }
        OnPropertyChanged(nameof(SelectedYear));
        OnPropertyChanged(nameof(SelectedProject));
        OnPropertyChanged(nameof(SelectedDiscipline));
        ApplyFilters();
        SetReady(ready);
    }

    private void SetFilter(ref string field, string? value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!_refreshingOptions && SetProperty(ref field, value ?? "", name)) ApplyFilters();
    }

    private void ClearFilters()
    {
        _selectedYear = _selectedProject = _selectedDiscipline = _selectedResponsibility = _keyword = "";
        OnPropertyChanged(nameof(SelectedYear));
        OnPropertyChanged(nameof(SelectedProject));
        OnPropertyChanged(nameof(SelectedDiscipline));
        OnPropertyChanged(nameof(SelectedResponsibility));
        OnPropertyChanged(nameof(Keyword));
        ApplyFilters();
    }

    private void ApplyFilters()
    {
        var keyword = Keyword.Trim();
        int.TryParse(SelectedYear, CultureInfo.InvariantCulture, out var year);
        static bool Matches(string value, string filter) =>
            filter.Length == 0 || value.Equals(filter, StringComparison.OrdinalIgnoreCase);
        Entries = _all.Where(item => (SelectedYear.Length == 0 || item.Year == year)
            && Matches(item.ProjectNumber, SelectedProject)
            && Matches(item.Discipline, SelectedDiscipline) && Matches(item.Responsibility, SelectedResponsibility)
            && (keyword.Length == 0 || item.ProjectNumber.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || item.Discipline.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || item.Responsibility.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || item.DrawingSpecifications.Any(line => line.DrawingName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                || item.DrawingSummary.Contains(keyword, StringComparison.OrdinalIgnoreCase))).ToArray();
        SummaryItems = DrawingRecordExportService.BuildSummary(Entries);
        TotalDrawingCount = Entries.Sum(item => (long)item.DrawingCount);
        TotalFoldedA1 = Entries.Sum(item => item.FoldedA1);
        OnPropertyChanged(nameof(Entries));
        OnPropertyChanged(nameof(SummaryItems));
        OnPropertyChanged(nameof(TableRows));
        OnPropertyChanged(nameof(TotalRecordCount));
        OnPropertyChanged(nameof(TotalDrawingCount));
        OnPropertyChanged(nameof(TotalFoldedA1));
        OnPropertyChanged(nameof(HasEntries));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyActionLabel));
        OnPropertyChanged(nameof(EmptyAction));
        ExportCommand.RaiseCanExecuteChanged();
    }

    private async Task EditAsync(DrawingRecord? source)
    {
        var version = _version;
        var disciplines = (await _options.GetAsync("Discipline")).Concat(_all.Select(item => item.Discipline))
            .Concat(_conditions.SelectMany(item => new[] { item.IssuingDiscipline, item.ReceivingDiscipline }))
            .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s).ToArray();
        if (version != _version) return;
        var projects = _all.Select(item => item.ProjectNumber).Concat(_conditions.Select(item => item.ProjectNumber))
            .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, ProjectNumberComparer.Instance).ToArray();
        var editor = new DrawingRecordEditorViewModel(source, projects, disciplines);
        if (source is null)
        {
            if (SelectedYear.Length > 0) editor.Year = SelectedYear;
            editor.ProjectNumber = SelectedProject;
            editor.Discipline = SelectedDiscipline;
            if (SelectedResponsibility.Length > 0) editor.Responsibility = SelectedResponsibility;
        }
        if (!_dialogs.ShowDrawingRecordEditor(editor)) return;
        if (editor.IsDeleteRequested && (source is null || !_dialogs.Confirm("删除图纸量记录",
            $"确定删除 {source.Year} 年 {source.ProjectNumber} · {source.Discipline} · {source.Responsibility} 的整条记录？\n将同时删除 {source.DrawingSpecifications.Count} 项图纸，共 {source.DrawingCount} 张。", "删除"))) return;
        using var operation = await _operations.EnterAsync();
        if (version != _version)
        {
            _notifications.Notify("数据已刷新，请重新打开图纸量记录。");
            return;
        }
        if (editor.IsDeleteRequested) await _repository.DeleteAsync(source!.Id);
        else if (editor.Result is { } record) await _repository.SaveAsync(record);
        else return;
        await ReloadAsync();
        if (!HasError) _notifications.Notify(editor.IsDeleteRequested ? "已删除图纸量记录" : "已保存图纸量记录");
    }

    private async Task ExportAsync()
    {
        var entries = Entries;
        var file = _files.PickSaveFile("导出图纸量汇总和明细", $"图纸量汇总_{DateTime.Now:yyyyMMdd}.xlsx",
            "Excel 工作簿 (*.xlsx)|*.xlsx", ".xlsx");
        if (file is null) return;
        await _export.ExportAsync(file, entries);
        _notifications.Notify($"图纸量汇总已导出：{file}");
    }
}
