using System.IO;
using KanbanForOne.Models;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Modules.DesignConditions.Services;
using KanbanForOne.Modules.DesignConditions.ViewModels;
using KanbanForOne.Services;
using KanbanForOne.ViewModels;
using Microsoft.Data.Sqlite;

namespace KanbanForOne.Tests;

public sealed class WorkHourSummaryViewModelTests
{
    [Fact]
    public async Task Dimension_filters_update_visible_summaries_and_totals_with_and_semantics()
    {
        var testRoot = CreateTestRoot();
        try
        {
            var database = new DatabaseService(Path.Combine(testRoot, "Kanban41.db"));
            await database.InitializeAsync();
            var repository = new WorkHourRepository(database);
            var date = DateTime.Today;
            await repository.UpsertAsync(CreateEntry(date, "P1001", "Pipe", "Design", 100));
            await repository.UpsertAsync(CreateEntry(date, "P1001", "Pipe", "Review", 200));
            await repository.UpsertAsync(CreateEntry(date, "P2002", "Electrical", "Review", 300));

            var viewModel = CreateViewModel(repository, testRoot);
            await viewModel.EnsureLoadedAsync();

            Assert.Equal([string.Empty, "P1001", "P2002"], viewModel.ProjectFilterOptions);
            Assert.Equal([string.Empty, "Electrical", "Pipe"], viewModel.DisciplineFilterOptions);
            Assert.Equal([string.Empty, "Design", "Review"], viewModel.WorkActivityFilterOptions);
            Assert.Equal(3, viewModel.CombinationCount);
            Assert.Equal(600, viewModel.TotalHourUnits);

            viewModel.SelectedProjectFilter = "P1001";
            Assert.Equal(2, viewModel.CombinationCount);
            Assert.Equal(300, viewModel.TotalHourUnits);
            Assert.Equal(2, viewModel.TotalEntryCount);
            Assert.Equal([string.Empty, "Pipe"], viewModel.DisciplineFilterOptions);
            Assert.Equal([string.Empty, "Design", "Review"], viewModel.WorkActivityFilterOptions);

            viewModel.SelectedWorkActivityFilter = "Review";
            Assert.Single(viewModel.Summaries);
            Assert.Equal(200, viewModel.TotalHourUnits);
            Assert.Equal("P1001", viewModel.Summaries[0].ProjectNumber);
            Assert.Equal("Review", viewModel.Summaries[0].WorkActivity);
            Assert.Equal([string.Empty, "P1001", "P2002"], viewModel.ProjectFilterOptions);
            Assert.Equal([string.Empty, "Pipe"], viewModel.DisciplineFilterOptions);

            viewModel.SelectedProjectFilter = string.Empty;
            Assert.Equal(2, viewModel.CombinationCount);
            Assert.Equal(500, viewModel.TotalHourUnits);

            viewModel.SelectedDisciplineFilter = "Pipe";
            Assert.Single(viewModel.Summaries);
            Assert.Equal(200, viewModel.TotalHourUnits);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(testRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Dimension_filters_reset_invalid_selection_and_missing_selection_after_refresh()
    {
        var testRoot = CreateTestRoot();
        try
        {
            var database = new DatabaseService(Path.Combine(testRoot, "Kanban41.db"));
            await database.InitializeAsync();
            var repository = new WorkHourRepository(database);
            var date = DateTime.Today;
            var projectOne = CreateEntry(date, "P1001", "Pipe", "Design", 100);
            await repository.UpsertAsync(projectOne);
            await repository.UpsertAsync(CreateEntry(date, "P2002", "Electrical", "Review", 300));

            var viewModel = CreateViewModel(repository, testRoot);
            await viewModel.EnsureLoadedAsync();

            viewModel.SelectedProjectFilter = "P1001";
            Assert.DoesNotContain("Electrical", viewModel.DisciplineFilterOptions);
            Assert.Single(viewModel.Summaries);

            await repository.DeleteAsync(projectOne.Id);
            viewModel.Invalidate();
            await viewModel.EnsureLoadedAsync();

            Assert.Equal(string.Empty, viewModel.SelectedProjectFilter);
            Assert.Single(viewModel.Summaries);
            Assert.Equal("P2002", viewModel.Summaries[0].ProjectNumber);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(testRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Dimension_filter_refresh_ignores_transient_null_selection_from_two_way_binding()
    {
        var testRoot = CreateTestRoot();
        try
        {
            var database = new DatabaseService(Path.Combine(testRoot, "Kanban41.db"));
            await database.InitializeAsync();
            var repository = new WorkHourRepository(database);
            var date = DateTime.Today;
            await repository.UpsertAsync(CreateEntry(date, "P1001", "Pipe", "Design", 100));
            await repository.UpsertAsync(CreateEntry(date, "P2002", "Electrical", "Review", 300));

            var viewModel = CreateViewModel(repository, testRoot);
            await viewModel.EnsureLoadedAsync();

            var simulateBindingReset = false;
            viewModel.PropertyChanged += (_, args) =>
            {
                if (!simulateBindingReset
                    || args.PropertyName is not (
                        nameof(WorkHourSummaryViewModel.ProjectFilterOptions)
                        or nameof(WorkHourSummaryViewModel.DisciplineFilterOptions)
                        or nameof(WorkHourSummaryViewModel.WorkActivityFilterOptions)))
                {
                    return;
                }

                viewModel.SelectedProjectFilter = null!;
                viewModel.SelectedDisciplineFilter = null!;
                viewModel.SelectedWorkActivityFilter = null!;
            };

            simulateBindingReset = true;
            viewModel.SelectedProjectFilter = "P1001";

            Assert.Equal("P1001", viewModel.SelectedProjectFilter);
            Assert.Single(viewModel.Summaries);
            Assert.Equal("P1001", viewModel.Summaries[0].ProjectNumber);
            Assert.Equal([string.Empty, "Pipe"], viewModel.DisciplineFilterOptions);
            Assert.Equal([string.Empty, "Design"], viewModel.WorkActivityFilterOptions);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(testRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Single_entry_opens_in_edit_mode_and_cancel_leaves_data_unchanged()
    {
        var testRoot = CreateTestRoot();
        try
        {
            var database = new DatabaseService(Path.Combine(testRoot, "Kanban41.db"));
            await database.InitializeAsync();
            var repository = new WorkHourRepository(database);
            var entry = CreateEntry(DateTime.Today, "P1001", "Pipe", "Design", 125);
            await repository.UpsertAsync(entry);
            var dialogs = new TestDialogs();
            var vm = CreateViewModel(repository, testRoot, dialogs);
            var changed = false;
            vm.EntriesChanged += () => { changed = true; return Task.CompletedTask; };
            await vm.EnsureLoadedAsync();

            await vm.OpenSummaryAsync(Assert.Single(vm.Summaries));

            Assert.Equal(entry.Id, Assert.Single(dialogs.EditedIds));
            Assert.False(changed);
            Assert.Empty(vm.Entries);
            Assert.Equal(125, vm.TotalHourUnits);
            var saved = Assert.Single(await repository.GetByDateAsync(entry.WorkDate));
            Assert.Equal(entry.UpdatedAt, saved.UpdatedAt);
            Assert.Equal(entry.HourUnits, saved.HourUnits);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(testRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Editing_one_of_two_same_day_entries_refreshes_the_group_and_only_updates_the_chosen_id()
    {
        var testRoot = CreateTestRoot();
        try
        {
            var database = new DatabaseService(Path.Combine(testRoot, "Kanban41.db"));
            await database.InitializeAsync();
            var repository = new WorkHourRepository(database);
            var date = DateTime.Today;
            await repository.UpsertAsync(CreateEntry(date, "P1001", "Pipe", "Design", 100));
            await repository.UpsertAsync(CreateEntry(date, "P1001", "Pipe", "Design", 100));
            var dialogs = new TestDialogs { NewHourUnits = 275 };
            var vm = CreateViewModel(repository, testRoot, dialogs);
            var changes = 0;
            vm.EntriesChanged += () => { changes++; return Task.CompletedTask; };
            await vm.EnsureLoadedAsync();
            vm.SelectedProjectFilter = "P1001";
            await vm.OpenSummaryAsync(Assert.Single(vm.Summaries));
            Assert.Empty(dialogs.EditedIds);
            Assert.Equal(2, vm.Entries.Count);
            var other = vm.Entries[0];
            var chosen = vm.Entries[1];

            await vm.EditEntryAsync(chosen);

            Assert.Equal(chosen.Id, Assert.Single(dialogs.EditedIds));
            Assert.Equal(1, changes);
            Assert.Equal("P1001", vm.SelectedProjectFilter);
            Assert.Equal(375, vm.TotalHourUnits);
            Assert.Equal(375, vm.SelectedSummary?.TotalHourUnits);
            Assert.Equal(2, vm.TotalEntryCount);
            Assert.Equal(275, Assert.Single(vm.Entries, item => item.Id == chosen.Id).HourUnits);
            var stored = await repository.GetByDateAsync(date);
            Assert.Equal(275, Assert.Single(stored, item => item.Id == chosen.Id).HourUnits);
            Assert.Equal(100, Assert.Single(stored, item => item.Id == other.Id).HourUnits);
            vm.CloseEntriesCommand.Execute(null);
            Assert.Null(vm.SelectedSummary);
            Assert.Empty(vm.Entries);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(testRoot, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Changing_project_or_date_range_prevents_editing_stale_entries(bool changeProject)
    {
        var testRoot = CreateTestRoot();
        try
        {
            var database = new DatabaseService(Path.Combine(testRoot, "Kanban41.db"));
            await database.InitializeAsync();
            var repository = new WorkHourRepository(database);
            var date = DateTime.Today;
            await repository.UpsertAsync(CreateEntry(date, "P1001", "Pipe", "Design", 100));
            await repository.UpsertAsync(CreateEntry(date, "P1001", "Pipe", "Design", 150));
            await repository.UpsertAsync(CreateEntry(date, "P2002", "Pipe", "Design", 200));
            var dialogs = new TestDialogs();
            var vm = CreateViewModel(repository, testRoot, dialogs);
            vm.SetQueryModeCommand.Execute("Range");
            await vm.EnsureLoadedAsync();
            await vm.OpenSummaryAsync(Assert.Single(vm.Summaries, item => item.ProjectNumber == "P1001"));
            var stale = vm.Entries[0];

            if (changeProject) vm.SelectedProjectFilter = "P2002";
            else vm.RangeStartDate = date.AddDays(1);

            Assert.Null(vm.SelectedSummary);
            Assert.Empty(vm.Entries);
            await vm.EditEntryAsync(stale);
            Assert.Empty(dialogs.EditedIds);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(testRoot, recursive: true);
        }
    }

    [Theory]
    [InlineData(2200, true)]
    [InlineData(2300, false)]
    public async Task Moving_out_of_range_checks_the_destination_day_before_updating_the_summary(int existingUnits, bool moved)
    {
        var testRoot = CreateTestRoot();
        try
        {
            var database = new DatabaseService(Path.Combine(testRoot, "Kanban41.db"));
            await database.InitializeAsync();
            var repository = new WorkHourRepository(database);
            var day = new DateTime(2026, 3, 31);
            var target = day.AddDays(1);
            var entry = CreateEntry(day, "P1001", "Pipe", "Design", 200);
            await repository.UpsertAsync(entry);
            await repository.UpsertAsync(CreateEntry(day, "P1001", "Pipe", "Design", 50));
            await repository.UpsertAsync(CreateEntry(target, "P2002", "Pipe", "Review", existingUnits));
            var dialogs = new TestDialogs { NewHourUnits = entry.HourUnits, NewDate = target };
            var vm = CreateViewModel(repository, testRoot, dialogs);
            vm.SetQueryModeCommand.Execute("Range");
            vm.RangeStartDate = vm.RangeEndDate = day;
            await vm.EnsureLoadedAsync();
            await vm.OpenSummaryAsync(Assert.Single(vm.Summaries));
            await vm.EditEntryAsync(vm.Entries.Single(item => item.Id == entry.Id));

            Assert.Equal(!moved, dialogs.DeclinedOvertime);
            Assert.Equal(moved ? 50 : 250, vm.TotalHourUnits);
            Assert.Equal(moved ? 1 : 2, vm.Entries.Count);
            Assert.Equal(moved, (await repository.GetByDateAsync(target)).Any(item => item.Id == entry.Id));
            Assert.True(vm.CanExport);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(testRoot, recursive: true);
        }
    }

    private static WorkHourSummaryViewModel CreateViewModel(WorkHourRepository repository, string testRoot, TestDialogs? dialogs = null)
    {
        dialogs ??= new TestDialogs();
        var notifications = new NotificationService();
        var service = new WorkHourOptionsService(Path.Combine(testRoot, "options.json"));
        var options = new WorkHourOptionsViewModel(service, notifications, dialogs);
        var editor = new WorkHourEntryEditor(repository, options, notifications, dialogs);
        return new WorkHourSummaryViewModel(repository, new WorkHourExportService(), notifications.Notify, new FilePickerService(), editor);
    }

    private sealed class TestDialogs : IDialogService
    {
        public List<Guid> EditedIds { get; } = [];
        public int? NewHourUnits { get; init; }
        public DateTime? NewDate { get; init; }
        public bool DeclinedOvertime { get; private set; }

        public WorkHourEntryDialogResult? EditWorkHourEntry(WorkHourEntry? entry, DateTime defaultDate,
            IReadOnlyList<string> disciplines, IReadOnlyList<string> workActivities, bool startInEditMode = false)
        {
            Assert.True(startInEditMode);
            Assert.NotNull(entry);
            EditedIds.Add(entry.Id);
            return NewHourUnits is not { } units ? null : new WorkHourEntryDialogResult(
                WorkHourDialogAction.Save, entry.Id, NewDate ?? entry.WorkDate, entry.ProjectNumber, entry.Discipline,
                entry.WorkActivity, units, entry.Remark, entry.CreatedAt);
        }

        public bool Confirm(string title, string message, string confirmText)
        {
            Assert.Contains("24 小时", title);
            DeclinedOvertime = true;
            return false;
        }

        public ArchiveSectionDialogResult? PickArchiveSection(IEnumerable<ArchiveSection> sections, ArchiveSection defaultSection) => throw new NotSupportedException();
        public ArchiveSectionDialogResult? PickExistingArchiveSection(IEnumerable<ArchiveSection> sections, ArchiveSection? selectedSection) => throw new NotSupportedException();
        public DesignConditionEditorAction ShowDesignConditionEditor(DesignConditionEditorViewModel editor, DesignConditionAttachmentStorageService storage) => throw new NotSupportedException();
        public bool ShowDrawingRecordEditor(DrawingRecordEditorViewModel editor) => throw new NotSupportedException();
    }

    private static WorkHourEntry CreateEntry(
        DateTime date,
        string projectNumber,
        string discipline,
        string workActivity,
        int hourUnits)
    {
        return new WorkHourEntry
        {
            WorkDate = date,
            ProjectNumber = projectNumber,
            Discipline = discipline,
            WorkActivity = workActivity,
            HourUnits = hourUnits,
            Remark = string.Empty,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now
        };
    }

    private static string CreateTestRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "KanbanForOne.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
