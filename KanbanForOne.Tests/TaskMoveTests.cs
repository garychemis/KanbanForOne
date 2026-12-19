using System.Collections.Specialized;
using System.IO;
using KanbanForOne.Models;
using KanbanForOne.Services;
using KanbanForOne.ViewModels;
using Microsoft.Data.Sqlite;
using TaskStatus = KanbanForOne.Models.TaskStatus;

namespace KanbanForOne.Tests;

public sealed class TaskMoveTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KanbanForOne.Tests", Guid.NewGuid().ToString("N"));
    private readonly WorkspaceFilterState _filter = new();
    private readonly NotificationService _notifications = new();
    private readonly DatabaseService _database;

    public TaskMoveTests() => _database = new DatabaseService(Path.Combine(_root, "Moves.db"));

    [Fact]
    public async Task Filtered_move_rotates_only_visible_slots_once_and_skips_both_adjacent_gaps()
    {
        _filter.CurrentFilter = "High";
        var board = await CreateBoardAsync(Card("A", 1), Card("hidden", 2, high: false),
            Card("B", 3), Card("C", 4), Card("D", 5));
        var a = board.TodoTasks[0];
        var actions = new List<NotifyCollectionChangedAction>();
        board.TodoTasks.CollectionChanged += (_, e) => actions.Add(e.Action);
        await ExecuteSqlAsync("""
            CREATE TRIGGER deny_content BEFORE UPDATE OF TagsJson, Title, Status, UpdatedAt, CompletedAt ON Tasks
            BEGIN SELECT RAISE(ABORT, 'unexpected content write'); END;
            CREATE TRIGGER deny_extra BEFORE UPDATE ON Tasks WHEN OLD.Title IN ('hidden','D')
            BEGIN SELECT RAISE(ABORT, 'unchanged row'); END;
            """);

        await MoveAsync(board, a, KanbanColumnKind.Todo, 0);
        await MoveAsync(board, a, KanbanColumnKind.Todo, 1);
        Assert.Empty(actions);
        Assert.False(_notifications.HasNotification);

        await MoveAsync(board, a, KanbanColumnKind.Todo, 3);
        Assert.Equal(NotifyCollectionChangedAction.Move, Assert.Single(actions));
        Assert.Equal(new[] { "B", "C", "A", "D" }, board.TodoTasks.Select(t => t.Title));
        Assert.Equal(new[] { "B", "hidden", "C", "A", "D" }, (await ReadAsync()).Select(t => t.Title));
        await MoveAsync(board, a, KanbanColumnKind.Todo, 0);
        Assert.Equal(new[] { "A", "hidden", "B", "C", "D" }, (await ReadAsync()).Select(t => t.Title));
    }

    [Fact]
    public async Task Duplicate_sort_values_survive_reload_and_a_failed_reverse_move()
    {
        var board = await CreateBoardAsync(Card("A", 1), Card("B", 1), Card("C", 2));
        var first = board.TodoTasks[0];
        var expected = board.TodoTasks.Skip(1).Append(first).Select(t => t.Id).ToArray();
        await MoveAsync(board, first, KanbanColumnKind.Todo, 3);
        Assert.Equal(expected, (await ReadAsync()).Select(t => t.Id));
        var before = board.TodoTasks.Select(State).ToArray();
        await ExecuteSqlAsync("CREATE TRIGGER deny_move BEFORE UPDATE ON Tasks BEGIN SELECT RAISE(ABORT, 'deny move'); END");
        await MoveAsync(board, first, KanbanColumnKind.Todo, 0);
        Assert.Contains("deny move", _notifications.NotificationText);
        Assert.Equal(before, board.TodoTasks.Select(State));
        Assert.Equal(before, (await ReadAsync()).Select(State));
    }

    [Fact]
    public async Task Moving_into_and_out_of_done_uses_visible_anchors_and_persists_timestamps()
    {
        _filter.CurrentFilter = "High";
        var board = await CreateBoardAsync(Card("move", 1), Card("stay", 2),
            Card("hidden", 0, TaskStatus.Done, false), Card("X", 1, TaskStatus.Done),
            Card("Y", 2, TaskStatus.Done), Card("tail", 3, TaskStatus.Done, false));
        var moved = board.TodoTasks[0];
        var previous = moved.UpdatedAt;
        await MoveAsync(board, moved, KanbanColumnKind.Done, 1);
        Assert.Equal(new[] { "X", "move", "Y" }, board.DoneTasks.Select(t => t.Title));
        Assert.NotNull(moved.CompletedAt);
        Assert.True(moved.UpdatedAt > previous);
        var saved = await ReadAsync();
        Assert.Equal(new[] { "hidden", "X", "move", "Y", "tail" },
            saved.Where(t => t.Status == TaskStatus.Done).Select(t => t.Title));
        Assert.Equal(State(moved), State(saved.Single(t => t.Id == moved.Id)));

        await MoveAsync(board, moved, KanbanColumnKind.Todo, 1);
        Assert.Equal(new[] { "stay", "move" }, board.TodoTasks.Select(t => t.Title));
        Assert.Null(moved.CompletedAt);
        Assert.Equal(State(moved), State((await ReadAsync()).Single(t => t.Id == moved.Id)));
    }

    [Fact]
    public async Task Failed_neighbor_update_rolls_back_the_whole_move_and_restores_completion()
    {
        var board = await CreateBoardAsync(Card("move", 0, TaskStatus.Done), Card("A", 0), Card("B", 1));
        var before = board.AllTasks.Select(State).ToArray();
        await ExecuteSqlAsync("""
            CREATE TRIGGER deny_neighbor BEFORE UPDATE ON Tasks WHEN OLD.Title = 'B'
            BEGIN SELECT RAISE(ABORT, 'deny neighbor'); END;
            """);
        await MoveAsync(board, board.DoneTasks[0], KanbanColumnKind.Todo, 0);
        Assert.Contains("deny neighbor", _notifications.NotificationText);
        Assert.Equal("move", Assert.Single(board.DoneTasks).Title);
        Assert.Equal(before, board.AllTasks.Select(State));
        Assert.Equal(before, (await ReadAsync()).Select(State));
    }

    private static TaskItem Card(string title, int order, TaskStatus status = TaskStatus.Todo, bool high = true)
        => new()
        {
            Title = title, SortOrder = order, Status = status,
            Priority = high ? TaskPriority.High : TaskPriority.Medium,
            UpdatedAt = DateTime.Today.AddDays(-1)
        };

    private static (Guid, int, TaskStatus, DateTime, DateTime?) State(TaskItem item) =>
        (item.Id, item.SortOrder, item.Status, item.UpdatedAt, item.CompletedAt);

    private Task<IReadOnlyList<TaskItem>> ReadAsync() => new TaskRepository(_database).GetActiveAsync();

    private async Task<BoardViewModel> CreateBoardAsync(params TaskItem[] tasks)
    {
        await _database.InitializeAsync();
        var repository = new TaskRepository(_database);
        await repository.UpsertRangeAsync(tasks);
        var attachments = new AttachmentRepository(_database);
        var storage = new AttachmentStorageService();
        var board = new BoardViewModel(repository, new NoteRepository(_database), attachments,
            new ArchiveSectionRepository(_database), storage, new AttachmentOrchestrator(storage, attachments),
            _notifications, _filter, new DialogService(), new FilePickerService(), new ClipboardService());
        await board.InitializeWorkspaceAsync();
        board.Refresh();
        return board;
    }

    private async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = _database.CreateConnection();
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task MoveAsync(BoardViewModel board, TaskItem task, KanbanColumnKind lane, int index)
    {
        var command = board.MoveCardCommand;
        var payload = new CardDropPayload(task, lane, index);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, EventArgs args)
        {
            if (command.CanExecute(payload)) completed.TrySetResult();
        }
        command.CanExecuteChanged += OnChanged;
        try
        {
            command.Execute(payload);
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
        finally
        {
            command.CanExecuteChanged -= OnChanged;
        }
    }

    public void Dispose()
    {
        using (var connection = _database.CreateConnection())
            SqliteConnection.ClearPool(connection);
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
