using System.Collections.ObjectModel;
using KanbanForOne.Models;
using KanbanForOne.Services;

namespace KanbanForOne.ViewModels;

public sealed class WorkHourSummaryViewModel : ObservableObject
{
    private readonly WorkHourRepository _repository;
    private readonly WorkHourExportService _exportService;
    private readonly WorkHourEntryEditor _editor;
    private readonly Action<string> _notify;
    private readonly IFilePickerService _filePickers;
    private bool _isMonthMode = true;
    private int _selectedYear = DateTime.Today.Year;
    private int _selectedMonth = DateTime.Today.Month;
    private DateTime? _rangeStartDate;
    private DateTime? _rangeEndDate;
    private DateTime _currentStartDate;
    private DateTime _currentEndDate;
    private bool _isLoading;
    private bool _isLoaded;
    private bool _isQueryDirty = true;
    private int _queryVersion;
    private IReadOnlyList<WorkHourSummaryItem> _allSummaries = [];
    private IReadOnlyList<string> _projectFilterOptions = [string.Empty];
    private IReadOnlyList<string> _disciplineFilterOptions = [string.Empty];
    private IReadOnlyList<string> _workActivityFilterOptions = [string.Empty];
    private string _selectedProjectFilter = string.Empty;
    private string _selectedDisciplineFilter = string.Empty;
    private string _selectedWorkActivityFilter = string.Empty;
    private bool _isRefreshingDimensionFilters;

    public WorkHourSummaryViewModel(
        WorkHourRepository repository,
        WorkHourExportService exportService,
        Action<string> notify,
        IFilePickerService filePickers,
        WorkHourEntryEditor editor)
    {
        _repository = repository;
        _exportService = exportService;
        _notify = notify;
        _filePickers = filePickers;
        _editor = editor;

        var firstOfMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _rangeStartDate = firstOfMonth;
        _rangeEndDate = firstOfMonth.AddMonths(1).AddDays(-1);

        SetQueryModeCommand = new RelayCommand(SetQueryMode);
        PreviousMonthCommand = new RelayCommand(PreviousMonthAsync);
        NextMonthCommand = new RelayCommand(NextMonthAsync);
        GoToCurrentMonthCommand = new RelayCommand(GoToCurrentMonthAsync);
        RefreshCommand = new RelayCommand(RefreshAsync, _ => CanRefresh);
        ExportCommand = new RelayCommand(ExportAsync, _ => CanExport);
        OpenSummaryCommand = new RelayCommand(OpenSummaryAsync, _ => CanOpenRecords);
        EditEntryCommand = new RelayCommand(EditEntryAsync, _ => CanOpenRecords);
        CloseEntriesCommand = new RelayCommand(() => SetEntries(null, []));
    }

    public ObservableCollection<WorkHourSummaryItem> Summaries { get; } = new();

    public WorkHourSummaryItem? SelectedSummary { get; private set; }
    public IReadOnlyList<WorkHourEntry> Entries { get; private set; } = [];
    public bool IsShowingEntries => SelectedSummary is not null;

    internal event Func<Task>? EntriesChanged;

    public IReadOnlyList<string> ProjectFilterOptions
    {
        get => _projectFilterOptions;
        private set => SetProperty(ref _projectFilterOptions, value);
    }

    public IReadOnlyList<string> DisciplineFilterOptions
    {
        get => _disciplineFilterOptions;
        private set => SetProperty(ref _disciplineFilterOptions, value);
    }

    public IReadOnlyList<string> WorkActivityFilterOptions
    {
        get => _workActivityFilterOptions;
        private set => SetProperty(ref _workActivityFilterOptions, value);
    }

    public IReadOnlyList<int> YearOptions { get; } = Enumerable.Range(1990, 111).ToArray();

    public IReadOnlyList<int> MonthOptions { get; } = Enumerable.Range(1, 12).ToArray();

    public RelayCommand SetQueryModeCommand { get; }

    public RelayCommand PreviousMonthCommand { get; }

    public RelayCommand NextMonthCommand { get; }

    public RelayCommand GoToCurrentMonthCommand { get; }

    public RelayCommand RefreshCommand { get; }

    public RelayCommand ExportCommand { get; }

    public RelayCommand OpenSummaryCommand { get; }
    public RelayCommand EditEntryCommand { get; }
    public RelayCommand CloseEntriesCommand { get; }

    public string SelectedProjectFilter
    {
        get => _selectedProjectFilter;
        set => SetDimensionFilter(ref _selectedProjectFilter, value, nameof(SelectedProjectFilter));
    }

    public string SelectedDisciplineFilter
    {
        get => _selectedDisciplineFilter;
        set => SetDimensionFilter(ref _selectedDisciplineFilter, value, nameof(SelectedDisciplineFilter));
    }

    public string SelectedWorkActivityFilter
    {
        get => _selectedWorkActivityFilter;
        set => SetDimensionFilter(ref _selectedWorkActivityFilter, value, nameof(SelectedWorkActivityFilter));
    }

    public bool IsMonthMode
    {
        get => _isMonthMode;
        private set
        {
            if (SetProperty(ref _isMonthMode, value))
            {
                OnPropertyChanged(nameof(IsRangeMode));
                MarkQueryDirty();
            }
        }
    }

    public bool IsRangeMode => !IsMonthMode;

    public int SelectedYear
    {
        get => _selectedYear;
        set
        {
            if (SetProperty(ref _selectedYear, value))
            {
                MarkQueryDirty();
                RefreshSelectedMonth();
            }
        }
    }

    public int SelectedMonth
    {
        get => _selectedMonth;
        set
        {
            var normalized = Math.Clamp(value, 1, 12);
            if (SetProperty(ref _selectedMonth, normalized))
            {
                MarkQueryDirty();
                RefreshSelectedMonth();
            }
        }
    }

    public DateTime? RangeStartDate
    {
        get => _rangeStartDate;
        set
        {
            if (SetProperty(ref _rangeStartDate, value?.Date))
            {
                MarkQueryDirty();
            }
        }
    }

    public DateTime? RangeEndDate
    {
        get => _rangeEndDate;
        set
        {
            if (SetProperty(ref _rangeEndDate, value?.Date))
            {
                MarkQueryDirty();
            }
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(IsEmpty));
                OnPropertyChanged(nameof(CanRefresh));
                OnPropertyChanged(nameof(CanUseDimensionFilters));
                RefreshCommand.RaiseCanExecuteChanged();
                NotifyResultCommands();
            }
        }
    }

    public bool HasSummaries => Summaries.Count > 0;

    public bool HasUnfilteredSummaries => _allSummaries.Count > 0;

    public bool IsEmpty => !IsLoading && !HasSummaries;

    public bool HasActiveDimensionFilters => !string.IsNullOrEmpty(_selectedProjectFilter)
                                             || !string.IsNullOrEmpty(_selectedDisciplineFilter)
                                             || !string.IsNullOrEmpty(_selectedWorkActivityFilter);

    public bool CanUseDimensionFilters => !IsLoading && HasUnfilteredSummaries;

    public string EmptyStateTitle => HasUnfilteredSummaries && HasActiveDimensionFilters
        ? "当前筛选条件下没有匹配的人工时"
        : "当前范围没有人工时";

    public string EmptyStateDescription => HasUnfilteredSummaries && HasActiveDimensionFilters
        ? "将一个或多个筛选下拉框恢复为空白。"
        : "调整时间范围，然后重新应用条件。";

    public bool CanRefresh => !IsLoading && TryGetSelectedRange(out _, out _);

    public bool CanOpenRecords => !IsLoading && HasSummaries && !_isQueryDirty;

    public bool CanExport => CanOpenRecords;

    public int TotalHourUnits => Summaries.Sum(item => item.TotalHourUnits);

    public string TotalHoursValueDisplay => WorkHourValueConverter.FormatHours(TotalHourUnits);

    public string TotalHoursDisplay => $"{WorkHourValueConverter.FormatHours(TotalHourUnits)} 小时";

    public int TotalEntryCount => Summaries.Sum(item => item.EntryCount);

    public int CombinationCount => Summaries.Count;

    public int MaxSummaryHourUnits => Math.Max(1, Summaries.Select(item => item.TotalHourUnits).DefaultIfEmpty(1).Max());

    public string CurrentDateRangeDisplay => _isLoaded
        ? $"{_currentStartDate:yyyy.MM.dd}~{_currentEndDate:yyyy.MM.dd}"
        : "尚未查询";

    public string CurrentRangeQueryDisplay
    {
        get
        {
            if (!_isLoaded)
            {
                return "当前汇总区间：尚未查询";
            }

            var pendingHint = _isQueryDirty ? " · 新区间尚未应用，点击应用后更新" : string.Empty;
            return $"当前汇总区间：{_currentStartDate:yyyy.MM.dd} — {_currentEndDate:yyyy.MM.dd}{pendingHint}";
        }
    }

    public async Task EnsureLoadedAsync()
    {
        if (!_isLoaded || _isQueryDirty)
        {
            await RefreshAsync(null);
        }
    }

    public void Invalidate()
    {
        MarkQueryDirty();
    }

    private void SetEntries(WorkHourSummaryItem? summary, IReadOnlyList<WorkHourEntry> entries)
    {
        SelectedSummary = summary;
        Entries = entries;
        OnPropertyChanged(nameof(SelectedSummary));
        OnPropertyChanged(nameof(Entries));
        OnPropertyChanged(nameof(IsShowingEntries));
    }

    internal async Task OpenSummaryAsync(object? parameter)
    {
        if (!CanOpenRecords || parameter is not WorkHourSummaryItem summary || !Summaries.Contains(summary)) return;

        var version = _queryVersion;
        var entries = await _repository.GetBySummaryAsync(_currentStartDate, _currentEndDate, summary);
        if (version != _queryVersion || !CanOpenRecords || !Summaries.Contains(summary)) return;

        if (entries.Count == 1)
        {
            await EditAndRefreshAsync(entries[0]);
        }
        else if (entries.Count > 1)
        {
            SetEntries(summary, entries);
        }
        else
        {
            await RefreshAsync(null);
        }
    }

    internal Task EditEntryAsync(object? parameter) =>
        CanOpenRecords && parameter is WorkHourEntry entry && Entries.Contains(entry)
            ? EditAndRefreshAsync(entry)
            : Task.CompletedTask;

    private async Task EditAndRefreshAsync(WorkHourEntry entry)
    {
        var version = _queryVersion;
        try
        {
            IsLoading = true;
            var result = await _editor.ShowAsync(entry, entry.WorkDate, startInEditMode: true);
            if (result is null) return;

            if (EntriesChanged is { } refreshCalendar) await refreshCalendar();
            // 保存期间若用户改了区间，不能替他应用尚未确认的日期。
            if (!_isQueryDirty) await RefreshAsync(null);
        }
        finally
        {
            if (version == _queryVersion) IsLoading = false;
        }
    }

    private void SetQueryMode(object? parameter)
    {
        if (parameter is not string mode || mode is not ("Month" or "Range"))
        {
            return;
        }

        var useMonthMode = mode == "Month";
        if (IsMonthMode == useMonthMode)
        {
            return;
        }

        IsMonthMode = useMonthMode;
        OnPropertyChanged(nameof(CurrentRangeQueryDisplay));
        if (useMonthMode)
        {
            _ = RefreshAsync(null);
        }
    }

    private void RefreshSelectedMonth()
    {
        if (IsMonthMode)
        {
            _ = RefreshAsync(null);
        }
    }

    private async Task PreviousMonthAsync(object? _)
    {
        SetSelectedMonth(new DateTime(SelectedYear, SelectedMonth, 1).AddMonths(-1));
        await RefreshAsync(null);
    }

    private async Task NextMonthAsync(object? _)
    {
        SetSelectedMonth(new DateTime(SelectedYear, SelectedMonth, 1).AddMonths(1));
        await RefreshAsync(null);
    }

    private async Task GoToCurrentMonthAsync(object? _)
    {
        SetSelectedMonth(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1));
        await RefreshAsync(null);
    }

    private void SetSelectedMonth(DateTime month)
    {
        _selectedYear = month.Year;
        _selectedMonth = month.Month;
        OnPropertyChanged(nameof(SelectedYear));
        OnPropertyChanged(nameof(SelectedMonth));
        MarkQueryDirty();
    }

    private async Task RefreshAsync(object? _)
    {
        if (!TryGetSelectedRange(out var startDate, out var endDate))
        {
            _notify("请选择有效的人工时汇总日期范围");
            return;
        }

        var version = ++_queryVersion;
        try
        {
            IsLoading = true;
            var previous = SelectedSummary;
            var summaries = await _repository.GetSummaryAsync(startDate, endDate);
            if (version != _queryVersion)
            {
                return;
            }

            _allSummaries = summaries;
            RefreshDimensionFilterOptions();
            ApplyDimensionFilters();
            _currentStartDate = startDate;
            _currentEndDate = endDate;
            _isLoaded = true;
            _isQueryDirty = false;
            NotifyQueryStateChanged();

            // 工时、日期或组合改变后，按原分组的三个字段重新定位，不依赖总数和行号。
            if (previous is not null && Summaries.FirstOrDefault(item =>
                    item.ProjectNumber == previous.ProjectNumber &&
                    item.Discipline == previous.Discipline &&
                    item.WorkActivity == previous.WorkActivity) is { } current)
            {
                var entries = await _repository.GetBySummaryAsync(startDate, endDate, current);
                if (version == _queryVersion && !_isQueryDirty && entries.Count > 0)
                    SetEntries(current, entries);
            }
        }
        catch (Exception ex)
        {
            if (version != _queryVersion) return;
            MarkQueryDirty();
            _notify($"加载人工时汇总失败：{ex.Message}");
        }
        finally
        {
            if (version == _queryVersion)
            {
                IsLoading = false;
            }
        }
    }

    private async Task ExportAsync(object? _)
    {
        if (!CanExport)
        {
            return;
        }

        var file = _filePickers.PickSaveFile(
            "导出人工时汇总",
            $"人工时汇总_{_currentStartDate:yyyyMMdd}-{_currentEndDate:yyyyMMdd}.xlsx",
            "Excel 工作簿 (*.xlsx)|*.xlsx",
            ".xlsx");

        if (file is null)
        {
            return;
        }

        try
        {
            IsLoading = true;
            var summaries = Summaries.ToArray();
            var startDate = _currentStartDate;
            var endDate = _currentEndDate;
            var projectFilter = _selectedProjectFilter;
            var disciplineFilter = _selectedDisciplineFilter;
            var workActivityFilter = _selectedWorkActivityFilter;
            var details = (await _repository.GetByDateRangeAsync(startDate, endDate))
                .Where(entry => MatchesDimensionFilters(
                    entry.ProjectNumber,
                    entry.Discipline,
                    entry.WorkActivity,
                    projectFilter,
                    disciplineFilter,
                    workActivityFilter))
                .ToArray();
            await _exportService.ExportAsync(
                file,
                startDate,
                endDate,
                summaries,
                details);
            _notify($"人工时汇总已导出：{file}");
        }
        catch (Exception ex)
        {
            _notify($"导出人工时汇总失败：{ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private bool TryGetSelectedRange(out DateTime startDate, out DateTime endDate)
    {
        if (IsMonthMode)
        {
            startDate = new DateTime(SelectedYear, SelectedMonth, 1);
            endDate = startDate.AddMonths(1).AddDays(-1);
            return true;
        }

        startDate = RangeStartDate?.Date ?? default;
        endDate = RangeEndDate?.Date ?? default;
        return RangeStartDate.HasValue && RangeEndDate.HasValue && startDate <= endDate;
    }

    private void MarkQueryDirty()
    {
        _isQueryDirty = true;
        if (IsShowingEntries) SetEntries(null, []);

        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(CurrentRangeQueryDisplay));
        RefreshCommand.RaiseCanExecuteChanged();
        NotifyResultCommands();
    }

    private void NotifyResultCommands()
    {
        OnPropertyChanged(nameof(CanOpenRecords));
        OnPropertyChanged(nameof(CanExport));
        OpenSummaryCommand.RaiseCanExecuteChanged();
        EditEntryCommand.RaiseCanExecuteChanged();
        ExportCommand.RaiseCanExecuteChanged();
    }

    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(HasSummaries));
        OnPropertyChanged(nameof(HasUnfilteredSummaries));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasActiveDimensionFilters));
        OnPropertyChanged(nameof(CanUseDimensionFilters));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));
        OnPropertyChanged(nameof(TotalHourUnits));
        OnPropertyChanged(nameof(TotalHoursValueDisplay));
        OnPropertyChanged(nameof(TotalHoursDisplay));
        OnPropertyChanged(nameof(TotalEntryCount));
        OnPropertyChanged(nameof(CombinationCount));
        OnPropertyChanged(nameof(MaxSummaryHourUnits));
        OnPropertyChanged(nameof(CurrentDateRangeDisplay));
        OnPropertyChanged(nameof(CurrentRangeQueryDisplay));
        NotifyResultCommands();
    }

    private void NotifyQueryStateChanged()
    {
        OnPropertyChanged(nameof(HasUnfilteredSummaries));
        OnPropertyChanged(nameof(CanUseDimensionFilters));
        OnPropertyChanged(nameof(CurrentDateRangeDisplay));
        OnPropertyChanged(nameof(CurrentRangeQueryDisplay));
        NotifyResultCommands();
    }

    private void SetDimensionFilter(ref string field, string? value, string propertyName)
    {
        if (_isRefreshingDimensionFilters)
        {
            return;
        }

        var normalized = value?.Trim() ?? string.Empty;
        if (!SetProperty(ref field, normalized, propertyName))
        {
            return;
        }

        RefreshDimensionFilterOptions();
        ApplyDimensionFilters();
    }

    private void RefreshDimensionFilterOptions()
    {
        _isRefreshingDimensionFilters = true;
        try
        {
            var attempt = 0;
            bool selectionChanged;
            IReadOnlyList<string> projectOptions;
            IReadOnlyList<string> disciplineOptions;
            IReadOnlyList<string> workActivityOptions;
            do
            {
                projectOptions = BuildDimensionFilterOptions(_allSummaries
                        .Where(item => MatchesDimension(item.Discipline, _selectedDisciplineFilter)
                                       && MatchesDimension(item.WorkActivity, _selectedWorkActivityFilter))
                        .Select(item => item.ProjectNumber));
                disciplineOptions = BuildDimensionFilterOptions(_allSummaries
                        .Where(item => MatchesDimension(item.ProjectNumber, _selectedProjectFilter)
                                       && MatchesDimension(item.WorkActivity, _selectedWorkActivityFilter))
                        .Select(item => item.Discipline));
                workActivityOptions = BuildDimensionFilterOptions(_allSummaries
                        .Where(item => MatchesDimension(item.ProjectNumber, _selectedProjectFilter)
                                       && MatchesDimension(item.Discipline, _selectedDisciplineFilter))
                        .Select(item => item.WorkActivity));

                selectionChanged = RestoreDimensionFilter(
                    ref _selectedProjectFilter,
                    projectOptions);
                selectionChanged |= RestoreDimensionFilter(
                    ref _selectedDisciplineFilter,
                    disciplineOptions);
                selectionChanged |= RestoreDimensionFilter(
                    ref _selectedWorkActivityFilter,
                    workActivityOptions);
                attempt++;
            } while (selectionChanged && attempt < 3);

            ProjectFilterOptions = projectOptions;
            DisciplineFilterOptions = disciplineOptions;
            WorkActivityFilterOptions = workActivityOptions;
        }
        finally
        {
            _isRefreshingDimensionFilters = false;
        }

        OnPropertyChanged(nameof(SelectedProjectFilter));
        OnPropertyChanged(nameof(SelectedDisciplineFilter));
        OnPropertyChanged(nameof(SelectedWorkActivityFilter));
    }

    private static bool RestoreDimensionFilter(ref string field, IReadOnlyList<string> options)
    {
        var current = field;
        var restored = options.FirstOrDefault(option => string.Equals(option, current, StringComparison.OrdinalIgnoreCase))
                       ?? string.Empty;
        if (string.Equals(field, restored, StringComparison.Ordinal))
        {
            return false;
        }

        field = restored;
        return true;
    }

    private void ApplyDimensionFilters()
    {
        if (IsShowingEntries) SetEntries(null, []);
        var filtered = _allSummaries
            .Where(item => MatchesDimensionFilters(
                item.ProjectNumber,
                item.Discipline,
                item.WorkActivity,
                _selectedProjectFilter,
                _selectedDisciplineFilter,
                _selectedWorkActivityFilter))
            .ToArray();
        Replace(Summaries, filtered);
        NotifySummaryChanged();
    }

    private static IReadOnlyList<string> BuildDimensionFilterOptions(IEnumerable<string> values)
    {
        return [
            string.Empty,
            .. values
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
        ];
    }

    private static bool MatchesDimensionFilters(
        string projectNumber,
        string discipline,
        string workActivity,
        string projectFilter,
        string disciplineFilter,
        string workActivityFilter)
    {
        return MatchesDimension(projectNumber, projectFilter)
               && MatchesDimension(discipline, disciplineFilter)
               && MatchesDimension(workActivity, workActivityFilter);
    }

    private static bool MatchesDimension(string value, string filter)
    {
        return string.IsNullOrEmpty(filter)
               || string.Equals(value, filter, StringComparison.OrdinalIgnoreCase);
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }
}
