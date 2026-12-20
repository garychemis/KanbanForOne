using System.Runtime.CompilerServices;
using KanbanForOne.Models;
using KanbanForOne.Services;

namespace KanbanForOne.ViewModels;

public sealed class ReviewOpinionsViewModel : ObservableObject
{
    private readonly ReviewOpinionRepository _repository;
    private readonly WorkHourOptionsViewModel _options;
    private readonly NotificationService _notifications;
    private readonly IDialogService _dialogs;
    private IReadOnlyList<ReviewOpinion> _allOpinions = [];
    private IReadOnlyList<ReviewProjectGroup> _allProjects = [];
    private int _groupCount;
    private int _collapsedGroups;
    private ReviewOpinion? _editing;
    private bool _isLoaded;
    private string _projectNumber = string.Empty;
    private string _discipline = string.Empty;
    private string _role = "校核";
    private DateTime _initialReviewDate = DateTime.Today;
    private DateTime? _reviewDate;
    private string _designFileName = string.Empty;
    private string _content = string.Empty;
    private string _searchText = string.Empty;

    public ReviewOpinionsViewModel(
        ReviewOpinionRepository repository,
        WorkHourOptionsViewModel options,
        NotificationService notifications,
        IDialogService dialogs)
    {
        _repository = repository;
        _options = options;
        _notifications = notifications;
        _dialogs = dialogs;
        _reviewDate = _initialReviewDate;
        SaveCommand = new RelayCommand(SaveAsync, _ => CanSave);
        DeleteCommand = new RelayCommand(DeleteAsync, _ => IsEditing);
        NewCommand = new RelayCommand(_ => Open(null), _ => IsEditing || HasChanges);
        OpenCommand = new RelayCommand(parameter => Open((ReviewOpinion?)parameter));
        ExpandAllCommand = new RelayCommand(_ => ExpandGroups(true), _ => CanExpandAll);
        CollapseAllCommand = new RelayCommand(_ => ExpandGroups(false), _ => CanCollapseAll);
    }

    public RelayCommand SaveCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand NewCommand { get; }
    public RelayCommand OpenCommand { get; }
    public RelayCommand ExpandAllCommand { get; }
    public RelayCommand CollapseAllCommand { get; }
    public IReadOnlyList<string> Roles { get; } = ["校核", "审核"];
    public IReadOnlyList<string> Disciplines { get; private set; } = [];
    public IReadOnlyList<ReviewOpinion> Opinions { get; private set; } = [];
    public IReadOnlyList<ReviewProjectGroup> Projects { get; private set; } = [];
    private bool CanExpandAll => _collapsedGroups > 0;
    private bool CanCollapseAll => _collapsedGroups < _groupCount;
    public bool IsLoaded => _isLoaded;
    public bool IsEditing => _editing is not null;
    public Guid? EditingId => _editing?.Id;
    public string EditorTitle => IsEditing ? "编辑意见" : "新增意见";
    public string EmptyMessage => _allOpinions.Count == 0 ? "暂无意见记录" : "没有符合搜索条件的意见";

    public string ProjectNumber
    {
        get => _projectNumber;
        set => SetField(ref _projectNumber, value);
    }

    public string Discipline
    {
        get => _discipline;
        set => SetField(ref _discipline, value);
    }

    public string Role
    {
        get => _role;
        set => SetField(ref _role, value);
    }

    public DateTime? ReviewDate
    {
        get => _reviewDate;
        set
        {
            if (SetProperty(ref _reviewDate, value?.Date)) NotifyEditorChanged();
        }
    }

    public string DesignFileName
    {
        get => _designFileName;
        set => SetField(ref _designFileName, value);
    }

    public string Content
    {
        get => _content;
        set => SetField(ref _content, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                RefreshResults();
            }
        }
    }

    public bool HasChanges =>
        ProjectNumber != (_editing?.ProjectNumber ?? string.Empty) ||
        Discipline != (_editing?.Discipline ?? string.Empty) ||
        Role != (_editing?.Role ?? Roles[0]) ||
        ReviewDate != _initialReviewDate ||
        DesignFileName != (_editing?.DesignFileName ?? string.Empty) ||
        Content != (_editing?.Content ?? string.Empty);

    private string? ValidationMessage
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ProjectNumber)) return "请填写项目号";
            if (string.IsNullOrWhiteSpace(Discipline)) return "请选择或输入专业";
            if (!Roles.Contains(Role)) return "请选择校核或审核";
            if (ReviewDate is null) return "请选择校审日期";
            if (string.IsNullOrWhiteSpace(Content)) return "请填写意见";
            return null;
        }
    }

    private bool CanSave => IsLoaded && HasChanges && ValidationMessage is null;
    public string SaveHint => ValidationMessage ?? (HasChanges ? "保存意见 (Ctrl+S)" : "意见尚未修改");

    public async Task EnsureLoadedAsync()
    {
        // 跨日重新进入时只刷新空白表单，不改动草稿或已有意见。
        if (!IsEditing && !HasChanges && ReviewDate != DateTime.Today) SetEditor(null);

        if (!_isLoaded)
        {
            _allOpinions = await _repository.GetAllAsync();
            RefreshHistory();
            _isLoaded = true;
            OnPropertyChanged(nameof(IsLoaded));
            SaveCommand.RaiseCanExecuteChanged();
        }

        RefreshDisciplines();
    }

    public void Invalidate()
    {
        _isLoaded = false;
        OnPropertyChanged(nameof(IsLoaded));
        _allOpinions = [];
        _allProjects = [];
        SetEditor(null);
        SetProperty(ref _searchText, string.Empty, nameof(SearchText));
        RefreshResults();
        RefreshDisciplines();
    }

    public bool ConfirmDiscardChanges() => !HasChanges ||
        _dialogs.Confirm("放弃未保存的意见", "当前意见尚未保存，确定放弃本次修改吗？", "放弃修改");

    private void Open(ReviewOpinion? opinion)
    {
        if (opinion is not null && opinion.Id == EditingId) return;
        if (ConfirmDiscardChanges()) SetEditor(opinion);
    }

    private void SetEditor(ReviewOpinion? opinion)
    {
        _editing = opinion;
        _initialReviewDate = opinion?.ReviewDate ?? DateTime.Today;
        ReviewDate = _initialReviewDate;
        ProjectNumber = opinion?.ProjectNumber ?? string.Empty;
        Discipline = opinion?.Discipline ?? string.Empty;
        Role = opinion?.Role ?? Roles[0];
        DesignFileName = opinion?.DesignFileName ?? string.Empty;
        Content = opinion?.Content ?? string.Empty;
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(EditingId));
        OnPropertyChanged(nameof(EditorTitle));
        DeleteCommand.RaiseCanExecuteChanged();
        NotifyEditorChanged();
    }

    private void SetField(ref string field, string value, [CallerMemberName] string? name = null)
    {
        if (SetProperty(ref field, value ?? string.Empty, name)) NotifyEditorChanged();
    }

    private void NotifyEditorChanged()
    {
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(SaveHint));
        SaveCommand.RaiseCanExecuteChanged();
        NewCommand.RaiseCanExecuteChanged();
    }

    internal async Task SaveAsync()
    {
        if (!CanSave || ReviewDate is not { } reviewDate) return;

        var now = DateTime.Now;
        var opinion = new ReviewOpinion(
            EditingId ?? Guid.NewGuid(),
            WorkHourValueConverter.NormalizeProjectNumber(ProjectNumber),
            Discipline.Trim(), Role, Content.Trim(), _editing?.CreatedAt ?? now, now,
            ReviewOpinion.NormalizeDesignFileName(DesignFileName))
        {
            ReviewDate = reviewDate
        };
        await _repository.UpsertAsync(opinion);
        _allOpinions = [opinion, .. _allOpinions.Where(item => item.Id != opinion.Id)];
        SetEditor(null);
        RefreshHistory(opinion);
        RefreshDisciplines();
        _notifications.Notify($"已保存{opinion.Role}意见");
    }

    internal async Task DeleteAsync()
    {
        if (_editing is not { } opinion || !_dialogs.Confirm(
                "删除意见", $"确定删除项目 {opinion.ProjectNumber} 的这条{opinion.Discipline}{opinion.Role}意见吗？删除后无法撤销。", "删除"))
        {
            return;
        }

        await _repository.DeleteAsync(opinion.Id);
        _allOpinions = _allOpinions.Where(item => item.Id != opinion.Id).ToList();
        SetEditor(null);
        RefreshHistory();
        RefreshDisciplines();
        _notifications.Notify("已删除意见");
    }

    private void RefreshDisciplines()
    {
        // 兼容设置中移除的专业及意见页手填的专业，不改写人工时配置。
        var choices = _options.WorkDisciplines.Concat(_allOpinions.Select(item => item.Discipline))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (Disciplines.SequenceEqual(choices)) return;
        Disciplines = choices;
        OnPropertyChanged(nameof(Disciplines));
    }

    private void RefreshHistory(ReviewOpinion? saved = null)
    {
        var previous = _allProjects.ToDictionary(project => project.ProjectNumber);
        _allProjects = ReviewProjectGroup.GroupOpinions(_allOpinions);
        foreach (var project in _allProjects)
        {
            previous.TryGetValue(project.ProjectNumber, out var old);
            var showSaved = project.ProjectNumber == saved?.ProjectNumber;
            project.IsExpanded = showSaved || (old?.IsExpanded ?? project == _allProjects[0]);
            if (old is null) continue;

            var collapsed = old.Disciplines.Where(group => !group.IsExpanded)
                .Select(group => group.Discipline).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var group in project.Disciplines)
            {
                group.IsExpanded = !collapsed.Contains(group.Discipline) ||
                    (showSaved && string.Equals(group.Discipline, saved?.Discipline, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (saved is not null && !Matches(saved, SearchText.Trim()))
            SetProperty(ref _searchText, string.Empty, nameof(SearchText));
        RefreshResults();
    }

    private void RefreshResults()
    {
        var query = SearchText.Trim();
        foreach (var group in ResultGroups()) group.ExpansionChanged = null;
        Opinions = query.Length == 0 ? _allOpinions : _allOpinions.Where(item => Matches(item, query)).ToList();
        // 搜索使用独立的展开树，清空搜索时恢复原树的折叠状态。
        Projects = query.Length == 0 ? _allProjects : ReviewProjectGroup.GroupOpinions(Opinions);
        _groupCount = _collapsedGroups = 0;
        foreach (var group in ResultGroups())
        {
            _groupCount++;
            if (!group.IsExpanded) _collapsedGroups++;
            group.ExpansionChanged = OnExpansionChanged;
        }
        OnPropertyChanged(nameof(Opinions));
        OnPropertyChanged(nameof(Projects));
        ExpandAllCommand.RaiseCanExecuteChanged();
        CollapseAllCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(EmptyMessage));
    }

    private IEnumerable<ReviewHistoryGroup> ResultGroups()
    {
        foreach (var project in Projects)
        {
            yield return project;
            foreach (var group in project.Disciplines) yield return group;
        }
    }

    private void OnExpansionChanged(bool expanded)
    {
        // 全部展开或折叠时每个节点只更新一次计数。
        var couldExpand = CanExpandAll;
        var couldCollapse = CanCollapseAll;
        _collapsedGroups += expanded ? -1 : 1;
        if (couldExpand != CanExpandAll) ExpandAllCommand.RaiseCanExecuteChanged();
        if (couldCollapse != CanCollapseAll) CollapseAllCommand.RaiseCanExecuteChanged();
    }

    private void ExpandGroups(bool expand)
    {
        foreach (var group in ResultGroups()) group.IsExpanded = expand;
    }

    private static bool Matches(ReviewOpinion item, string query) =>
        item.ProjectNumber.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        item.Discipline.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        item.Role.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        item.DesignFileName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        item.Content.Contains(query, StringComparison.OrdinalIgnoreCase);
}
