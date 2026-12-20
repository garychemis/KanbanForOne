using System.IO;
using KanbanForOne.Models;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Modules.DesignConditions.Services;
using KanbanForOne.Modules.DesignConditions.ViewModels;
using KanbanForOne.Services;
using KanbanForOne.ViewModels;
using Microsoft.Data.Sqlite;

namespace KanbanForOne.Tests;

public sealed class ReviewOpinionsViewModelTests : IAsyncLifetime
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("KanbanForOne.Reviews.");
    private readonly ConfirmDialogs _dialogs = new();
    private readonly DatabaseService _database;
    private readonly ReviewOpinionRepository _repository;
    private readonly WorkHourOptionsViewModel _options;
    private readonly ReviewOpinionsViewModel _vm;

    public ReviewOpinionsViewModelTests()
    {
        _database = new DatabaseService(Path.Combine(_root.FullName, "Kanban41.db"));
        _repository = new ReviewOpinionRepository(_database);
        var notifications = new NotificationService();
        var service = new WorkHourOptionsService(Path.Combine(_root.FullName, "options.json"));
        _options = new WorkHourOptionsViewModel(service, notifications, _dialogs);
        _vm = new ReviewOpinionsViewModel(_repository, _options, notifications, _dialogs);
    }

    public async ValueTask InitializeAsync()
    {
        await _database.InitializeAsync();
        await _options.LoadAsync();
        await _vm.EnsureLoadedAsync();
    }

    public ValueTask DisposeAsync()
    {
        using (var connection = _database.CreateConnection()) SqliteConnection.ClearPool(connection);
        _root.Delete(recursive: true);
        return ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(" \t", "管道", "校核", "调整标高")]
    [InlineData("P01", "  ", "校核", "调整标高")]
    [InlineData("P01", "管道", "设计", "调整标高")]
    [InlineData("P01", "管道", "审核", " \r\n ")]
    public void Save_requires_project_discipline_content_and_a_valid_role(string project, string discipline, string role, string content)
    {
        _vm.ProjectNumber = project;
        _vm.Discipline = discipline;
        _vm.Role = role;
        _vm.Content = content;
        Assert.False(_vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Save_normalizes_fields_keeps_line_breaks_and_edits_the_same_record()
    {
        Assert.Equal("校核", _vm.Role);
        await AddAsync(" p 10\t1 ", " 管道 ", "校核", "  调整标高\r\n补充尺寸  ");
        var saved = Assert.Single(_vm.Opinions);
        Assert.Equal("P101", saved.ProjectNumber);
        Assert.Equal("管道", saved.Discipline);
        Assert.Equal(DateTime.Today, saved.ReviewDate);
        Assert.Empty(saved.DesignFileName);
        Assert.Equal("调整标高\r\n补充尺寸", saved.Content);
        AssertBlankForm();

        _vm.OpenCommand.Execute(saved);
        Assert.True(_vm.IsEditing);
        Assert.False(_vm.HasChanges);
        Assert.False(_vm.SaveCommand.CanExecute(null));
        _vm.Role = "审核";
        Assert.True(_vm.SaveCommand.CanExecute(null));
        await _vm.SaveAsync();

        var updated = Assert.Single(await _repository.GetAllAsync());
        Assert.Equal(saved.Id, updated.Id);
        Assert.Equal("审核", updated.Role);
        Assert.Equal(saved.Content, updated.Content);
        AssertBlankForm();
    }

    [Fact]
    public async Task Review_date_is_required_and_can_be_corrected_independently_of_creation_time()
    {
        AssertBlankForm();
        var reviewDay = new DateTime(2024, 2, 29);
        _vm.ReviewDate = reviewDay.AddHours(14);
        Assert.True(_vm.HasChanges);
        Assert.False(_vm.ConfirmDiscardChanges());
        await _vm.EnsureLoadedAsync();
        Assert.Equal(reviewDay, _vm.ReviewDate);
        await AddAsync("P01", "管道", "审核", "复查标高");
        AssertBlankForm();

        var saved = Assert.Single(await _repository.GetAllAsync());
        Assert.Equal(reviewDay, saved.ReviewDate);
        _vm.OpenCommand.Execute(saved);
        Assert.Equal(reviewDay, _vm.ReviewDate);
        Assert.False(_vm.HasChanges);
        _vm.ReviewDate = null;
        Assert.Equal("请选择校审日期", _vm.SaveHint);
        Assert.False(_vm.SaveCommand.CanExecute(null));
        await _vm.SaveAsync();
        Assert.Equal(saved, Assert.Single(await _repository.GetAllAsync()));

        _vm.ReviewDate = reviewDay.AddDays(-1);
        Assert.True(_vm.SaveCommand.CanExecute(null));
        await _vm.SaveAsync();
        var corrected = Assert.Single(await _repository.GetAllAsync());
        Assert.Equal(saved.Id, corrected.Id);
        Assert.Equal(saved.CreatedAt, corrected.CreatedAt);
        Assert.Equal(reviewDay.AddDays(-1), corrected.ReviewDate);
        AssertBlankForm();
    }

    [Fact]
    public async Task Design_file_name_alone_marks_a_draft_and_can_be_edited_or_cleared()
    {
        _vm.DesignFileName = "  管道布置图\r\nA 版.dwg  ";
        Assert.True(_vm.HasChanges);
        Assert.True(_vm.NewCommand.CanExecute(null));
        Assert.False(_vm.SaveCommand.CanExecute(null));
        _vm.NewCommand.Execute(null);
        Assert.Equal("  管道布置图\r\nA 版.dwg  ", _vm.DesignFileName);

        await AddAsync("P01", "管道", "校核", "调整标高");
        var saved = Assert.Single(_vm.Opinions);
        Assert.Equal("管道布置图 A 版.dwg", saved.DesignFileName);
        Assert.Equal(saved, Assert.Single(await _repository.GetAllAsync()));
        AssertBlankForm();

        _vm.OpenCommand.Execute(saved);
        Assert.Equal(saved.DesignFileName, _vm.DesignFileName);
        Assert.False(_vm.HasChanges);
        _vm.DesignFileName = "管道布置图 B 版.dwg";
        Assert.True(_vm.SaveCommand.CanExecute(null));
        await _vm.SaveAsync();
        var updated = Assert.Single(await _repository.GetAllAsync());
        Assert.Equal(saved.Id, updated.Id);
        Assert.Equal("管道布置图 B 版.dwg", updated.DesignFileName);

        _vm.OpenCommand.Execute(updated);
        _vm.DesignFileName = string.Empty;
        Assert.True(_vm.SaveCommand.CanExecute(null));
        await _vm.SaveAsync();
        Assert.Empty(Assert.Single(await _repository.GetAllAsync()).DesignFileName);
        AssertBlankForm();
    }

    [Fact]
    public async Task Custom_discipline_stays_available_without_changing_work_hour_settings()
    {
        Assert.Contains("工艺", _vm.Disciplines);
        await AddAsync("P01", "自控", "审核", "补充仪表位号");
        _vm.Invalidate();
        await _vm.EnsureLoadedAsync();
        Assert.Contains("自控", _vm.Disciplines);
        Assert.DoesNotContain("自控", _options.WorkDisciplines);
    }

    [Fact]
    public async Task Search_matches_each_field_and_invalidation_discards_stale_data_and_drafts()
    {
        _vm.DesignFileName = "U100-PL-028.dwg";
        await AddAsync("ABC123", "管道", "审核", "补充支架标高");
        var first = Assert.Single(_vm.Opinions);
        await AddAsync("D456", "工艺", "校核", "核对流程图");
        foreach (var keyword in new[] { "bc1", "管", "审", "支架", "pl-028" })
        {
            _vm.SearchText = keyword;
            Assert.Equal(first.Id, Assert.Single(_vm.Opinions).Id);
        }

        _vm.OpenCommand.Execute(first);
        _vm.Content = "未保存的内容";
        await _repository.DeleteAsync(first.Id);
        _vm.Invalidate();
        AssertBlankForm();
        Assert.Empty(_vm.SearchText);
        Assert.Empty(_vm.Opinions);
        await _vm.EnsureLoadedAsync();
        Assert.Equal("D456", Assert.Single(_vm.Opinions).ProjectNumber);
    }

    [Fact]
    public async Task History_orders_project_numbers_naturally_and_groups_recent_opinions_by_discipline()
    {
        await AddAsync("P-2", "设备", "审核", "设备表");
        await AddAsync("P-02", "设备", "校核", "设备位号");
        await AddAsync("P-10A-9", "设备", "校核", "设备布置");
        await AddAsync("P-100000000000000000000", "设备", "校核", "设备清单");
        await AddAsync(" p-10a-11 ", "管道", "校核", "管径");
        await AddAsync("P-10A-11", "工艺", "审核", "流程");
        await AddAsync("P-10A-11", "管道", "审核", "标高");

        Assert.Equal(new[] { "P-100000000000000000000", "P-10A-11", "P-10A-9", "P-2", "P-02" },
            _vm.Projects.Select(project => project.ProjectNumber));
        var project = _vm.Projects[1];
        Assert.Equal(3, project.Count);
        Assert.Equal(1, project.CheckCount);
        Assert.Equal(2, project.AuditCount);
        Assert.Equal(new[] { "管道", "工艺" }, project.Disciplines.Select(group => group.Discipline));
        Assert.Equal(2, project.Disciplines[0].Count);
        Assert.Equal(new[] { "标高", "管径" }, project.Disciplines[0].Opinions.Select(opinion => opinion.Content));
    }

    [Fact]
    public async Task Search_expands_matches_without_losing_the_original_tree_state()
    {
        Assert.False(_vm.ExpandAllCommand.CanExecute(null));
        Assert.False(_vm.CollapseAllCommand.CanExecute(null));
        await AddAsync("P-2", "管道", "审核", "管径");
        await AddAsync("P-2", "工艺", "校核", "流程");
        await AddAsync("P-10", "设备", "校核", "设备表");
        _vm.Invalidate();
        await _vm.EnsureLoadedAsync();
        Assert.True(_vm.Projects[0].IsExpanded);
        Assert.False(_vm.Projects[1].IsExpanded);
        Assert.True(_vm.ExpandAllCommand.CanExecute(null));
        Assert.True(_vm.CollapseAllCommand.CanExecute(null));
        _vm.Projects[0].Disciplines[0].IsExpanded = false;
        _vm.SearchText = "审核";
        var match = Assert.Single(_vm.Projects);
        Assert.True(match.IsExpanded);
        Assert.True(Assert.Single(match.Disciplines).IsExpanded);
        Assert.Equal(1, match.AuditCount);
        Assert.Equal(0, match.CheckCount);
        Assert.False(_vm.ExpandAllCommand.CanExecute(null));
        Assert.True(_vm.CollapseAllCommand.CanExecute(null));
        _vm.CollapseAllCommand.Execute(null);
        Assert.False(match.IsExpanded);
        _vm.SearchText = "无匹配";
        Assert.Empty(_vm.Projects);
        Assert.False(_vm.ExpandAllCommand.CanExecute(null));
        Assert.False(_vm.CollapseAllCommand.CanExecute(null));
        _vm.SearchText = "";
        Assert.True(_vm.Projects[0].IsExpanded);
        Assert.False(_vm.Projects[0].Disciplines[0].IsExpanded);
        Assert.False(_vm.Projects[1].IsExpanded);
        Assert.All(_vm.Projects[1].Disciplines, group => Assert.True(group.IsExpanded));

        _vm.ExpandAllCommand.Execute(null);
        Assert.False(_vm.ExpandAllCommand.CanExecute(null));
        Assert.True(_vm.CollapseAllCommand.CanExecute(null));
        _vm.Projects[1].Disciplines[0].IsExpanded = false;
        Assert.True(_vm.ExpandAllCommand.CanExecute(null));
        Assert.True(_vm.CollapseAllCommand.CanExecute(null));
        _vm.Projects[1].Disciplines[0].IsExpanded = true;
        Assert.False(_vm.ExpandAllCommand.CanExecute(null));
        Assert.True(_vm.CollapseAllCommand.CanExecute(null));
        _vm.CollapseAllCommand.Execute(null);
        Assert.All(_vm.Projects, project =>
        {
            Assert.False(project.IsExpanded);
            Assert.All(project.Disciplines, group => Assert.False(group.IsExpanded));
        });
    }

    [Fact]
    public async Task Save_reveals_its_branch_and_prunes_empty_groups_after_edits_and_deletion()
    {
        await AddAsync("P-10", "设备", "校核", "设备表");
        await AddAsync("P-2", "工艺", "审核", "流程");
        await AddAsync("P-2", "管道", "校核", "管径");
        _vm.CollapseAllCommand.Execute(null);
        _vm.SearchText = "流程";
        _vm.OpenCommand.Execute(Assert.Single(_vm.Opinions));
        _vm.Discipline = "管道";
        _vm.Content = "核对标高";
        await _vm.SaveAsync();
        Assert.Empty(_vm.SearchText);
        Assert.False(_vm.Projects[0].IsExpanded);
        Assert.True(_vm.Projects[1].IsExpanded);
        var discipline = Assert.Single(_vm.Projects[1].Disciplines);
        Assert.True(discipline.IsExpanded);
        Assert.Equal(2, discipline.Count);
        Assert.Equal("核对标高", discipline.Opinions[0].Content);

        _vm.OpenCommand.Execute(Assert.Single(_vm.Projects[0].Disciplines[0].Opinions));
        _dialogs.Accept = true;
        await _vm.DeleteAsync();
        Assert.Equal("P-2", Assert.Single(_vm.Projects).ProjectNumber);
        Assert.False(_vm.ExpandAllCommand.CanExecute(null));
        Assert.True(_vm.CollapseAllCommand.CanExecute(null));
    }

    [Fact]
    public async Task Opening_another_record_and_starting_over_require_consent_to_discard_changes()
    {
        await AddAsync("P01", "管道", "审核", "调整标高");
        var saved = Assert.Single(_vm.Opinions);
        _vm.Content = "草稿";
        _vm.OpenCommand.Execute(saved);
        Assert.Equal("草稿", _vm.Content);
        Assert.False(_vm.IsEditing);

        _dialogs.Accept = true;
        _vm.OpenCommand.Execute(saved);
        Assert.Equal(saved.Content, _vm.Content);
        _vm.Content = "修改中";
        _dialogs.Accept = false;
        _vm.NewCommand.Execute(null);
        Assert.True(_vm.HasChanges);
        Assert.Equal("修改中", _vm.Content);
        _dialogs.Accept = true;
        _vm.NewCommand.Execute(null);
        AssertBlankForm();
        Assert.Equal(saved.Content, Assert.Single(_vm.Opinions).Content);
    }

    [Fact]
    public async Task Delete_requires_confirmation_and_only_removes_the_open_opinion()
    {
        await AddAsync("P01", "管道", "校核", "调整标高");
        var first = Assert.Single(_vm.Opinions);
        await AddAsync("P01", "管道", "校核", "补充尺寸");
        Assert.False(_vm.DeleteCommand.CanExecute(null));
        _vm.OpenCommand.Execute(first);
        Assert.True(_vm.DeleteCommand.CanExecute(null));
        await _vm.DeleteAsync();
        Assert.True(_vm.IsEditing);
        Assert.Equal(2, _vm.Opinions.Count);
        _dialogs.Accept = true;
        await _vm.DeleteAsync();
        AssertBlankForm();
        Assert.Equal("补充尺寸", Assert.Single(_vm.Opinions).Content);
        Assert.Equal("补充尺寸", Assert.Single(await _repository.GetAllAsync()).Content);
    }

    private async Task AddAsync(string project, string discipline, string role, string content)
    {
        _vm.ProjectNumber = project;
        _vm.Discipline = discipline;
        _vm.Role = role;
        _vm.Content = content;
        Assert.True(_vm.SaveCommand.CanExecute(null));
        await _vm.SaveAsync();
    }

    private void AssertBlankForm()
    {
        Assert.False(_vm.IsEditing);
        Assert.False(_vm.HasChanges);
        Assert.Empty(_vm.ProjectNumber);
        Assert.Empty(_vm.Discipline);
        Assert.Equal(DateTime.Today, _vm.ReviewDate);
        Assert.Empty(_vm.DesignFileName);
        Assert.Empty(_vm.Content);
        Assert.Equal("校核", _vm.Role);
    }

    private sealed class ConfirmDialogs : IDialogService
    {
        public bool ShowDrawingRecordEditor(DrawingRecordEditorViewModel editor) => false;
        public bool Accept { get; set; }
        public bool Confirm(string title, string message, string confirmText) => Accept;
        public ArchiveSectionDialogResult? PickArchiveSection(IEnumerable<ArchiveSection> sections, ArchiveSection defaultSection) => null;
        public ArchiveSectionDialogResult? PickExistingArchiveSection(IEnumerable<ArchiveSection> sections, ArchiveSection? selectedSection) => null;
        public WorkHourEntryDialogResult? EditWorkHourEntry(WorkHourEntry? entry, DateTime defaultDate, IReadOnlyList<string> disciplines, IReadOnlyList<string> workActivities, bool startInEditMode = false) => null;
        public DesignConditionEditorAction ShowDesignConditionEditor(DesignConditionEditorViewModel editor, DesignConditionAttachmentStorageService storage) => DesignConditionEditorAction.None;
    }
}
