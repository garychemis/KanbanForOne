using System.Collections.Specialized;
using System.IO;
using KanbanForOne.Models;
using KanbanForOne.Services;
using KanbanForOne.ViewModels;
using Microsoft.Data.Sqlite;

namespace KanbanForOne.Tests;

public sealed class NotesWorkspaceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KanbanForOne.Tests", Guid.NewGuid().ToString("N"));
    private readonly WorkspaceFilterState _filter = new();
    private readonly DatabaseService _database;

    public NotesWorkspaceTests()
    {
        _database = new DatabaseService(Path.Combine(_root, "Notes.db"));
    }

    [Fact]
    public async Task Notes_have_their_own_search_and_do_not_mask_empty_task_results()
    {
        var board = await CreateBoardAsync();
        _filter.SearchText = "泵房";
        foreach (var page in new[] { "Board", "WithAttachments" })
        {
            _filter.CurrentFilter = page;
            board.Refresh();
            Assert.False(board.IncludeNotes);
            Assert.Empty(board.Notes);
            Assert.True(board.ShowEmptyResult);
        }

        _filter.DateFilterStart = DateTime.Today.AddDays(2);
        _filter.CurrentFilter = "Notes";
        board.Refresh();
        Assert.Equal(3, board.VisibleNoteCount);
        foreach (var query in new[] { " 泵房 ", "复核", "设备", "p-001.DWG" })
        {
            board.NoteSearchText = query;
            Assert.Equal("泵房", Assert.Single(board.Notes).Title);
        }
        board.NoteSearchText = "无结果";
        Assert.Empty(board.Notes);
        _filter.CurrentFilter = "Board";
        board.Refresh();
        Assert.Empty(board.NoteSearchText);
        Assert.Equal("泵房", _filter.SearchText);
        Assert.Equal(DateTime.Today.AddDays(2), _filter.DateFilterStart);
        _filter.CurrentFilter = "Notes";
        board.Refresh();
        Assert.Equal(3, board.VisibleNoteCount);
    }

    [Fact]
    public async Task Moving_a_sticker_preserves_other_cards_and_round_trips_in_both_directions()
    {
        var board = await CreateBoardAsync();
        var original = board.Notes.ToArray();
        var actions = new List<NotifyCollectionChangedAction>();
        board.Notes.CollectionChanged += (_, args) => actions.Add(args.Action);
        await MoveAsync(board, original[0], 3);
        Assert.Equal(NotifyCollectionChangedAction.Move, Assert.Single(actions));
        Assert.Equal(new[] { original[1], original[2], original[0] }, board.Notes);
        var notes = new NoteRepository(_database);
        Assert.Equal(board.Notes.Select(n => n.Id), (await notes.GetActiveAsync()).Select(n => n.Id));

        await MoveAsync(board, original[0], 0);
        Assert.Equal(original, board.Notes);
        Assert.Equal(original.Select(n => n.Id), (await notes.GetActiveAsync()).Select(n => n.Id));
        board.NoteSearchText = "泵房";
        await MoveAsync(board, original[0], 2);
        board.NoteSearchText = string.Empty;
        Assert.Equal(original, board.Notes);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Move, NotifyCollectionChangedAction.Move },
            actions.Where(action => action == NotifyCollectionChangedAction.Move));
    }

    [Fact]
    public async Task Failed_reorder_restores_the_original_layout()
    {
        var board = await CreateBoardAsync();
        var original = board.Notes.Select(n => (n.Id, n.SortOrder)).ToArray();
        await ExecuteSqlAsync("CREATE TRIGGER deny_move BEFORE UPDATE ON Notes BEGIN SELECT RAISE(ABORT, 'test'); END");
        await MoveAsync(board, board.Notes[0], 3);
        Assert.Equal(original, board.Notes.Select(n => (n.Id, n.SortOrder)));
        Assert.Equal(original, (await new NoteRepository(_database).GetActiveAsync()).Select(n => (n.Id, n.SortOrder)));
    }

    [Fact]
    public async Task Each_color_round_trips_and_the_default_requires_no_settings_row()
    {
        await _database.InitializeAsync();
        var repository = new NoteRepository(_database);
        NoteColor[] colors = [NoteColor.Butter, NoteColor.Apricot, NoteColor.Rose, NoteColor.Coral, NoteColor.Lilac,
            NoteColor.Sky, NoteColor.Lagoon, NoteColor.Mint, NoteColor.Sage, NoteColor.Mist];
        var notes = colors.Select((color, i) =>
            new NoteItem { Title = color.ToString(), PaperColor = color, SortOrder = i }).ToArray();
        await repository.UpsertRangeAsync(notes);
        Assert.Equal(colors, (await repository.GetAllAsync()).Select(note => note.PaperColor));
        Assert.Null(await ReadColorSettingAsync(notes[0]));

        var last = notes[^1];
        last.IsArchived = true;
        last.ArchiveSectionId = ArchiveSection.DefaultId;
        await repository.UpsertAsync(last);
        var archived = Assert.Single(await repository.GetArchivedBySectionAsync(ArchiveSection.DefaultId));
        Assert.Equal(last.PaperColor, archived.PaperColor);
        Assert.Equal(last.PaperColor.ToString(), await ReadColorSettingAsync(last));
        await repository.DeleteAsync(last.Id);
        Assert.Null(await ReadColorSettingAsync(last));

        notes[1].PaperColor = NoteColor.Butter;
        await repository.UpsertAsync(notes[1]);
        Assert.Null(await ReadColorSettingAsync(notes[1]));
        await ExecuteSqlAsync("UPDATE AppSettings SET Value = '2' WHERE Value = 'Rose'");
        await ExecuteSqlAsync("UPDATE AppSettings SET Value = 'unknown' WHERE Value = 'Coral'");
        var reloaded = await repository.GetActiveAsync();
        Assert.All(reloaded.Take(4), note => Assert.Equal(NoteColor.Butter, note.PaperColor));
        Assert.Equal(colors[4..^1], reloaded.Skip(4).Select(note => note.PaperColor));
    }

    [Fact]
    public async Task Changing_only_paper_color_can_be_cancelled_then_saved_in_the_editor()
    {
        var board = await CreateBoardAsync();
        var note = board.Notes[0];
        board.OpenNoteCommand.Execute(note);
        board.EditSpotlightCommand.Execute(null);
        board.NoteColorDraft = NoteColor.Sky;
        Assert.True(board.HasUnsavedNoteChanges);
        Assert.True(board.SaveNoteCommand.CanExecute(null));
        Assert.Equal(NoteColor.Butter, note.PaperColor);
        Assert.False(board.ChangeNoteColorCommand.CanExecute((note, NoteColor.Rose)));
        board.CancelSpotlightEditCommand.Execute(null);
        Assert.Equal(NoteColor.Butter, board.NoteColorDraft);
        Assert.False(board.HasUnsavedNoteChanges);
        Assert.Null(await ReadColorSettingAsync(note));

        board.EditSpotlightCommand.Execute(null);
        board.NoteColorDraft = NoteColor.Mint;
        await ExecuteCommandAsync(board.SaveNoteCommand, null, () => !board.IsNoteSpotlightEditing);
        Assert.False(board.HasUnsavedNoteChanges);
        Assert.Equal(NoteColor.Mint, note.PaperColor);
        Assert.Equal("Mint", await ReadColorSettingAsync(note));
        board.CompleteSpotlightClose();
        Assert.Equal(NoteColor.Butter, board.NoteColorDraft);
        board.OpenNoteCommand.Execute(note);
        Assert.Equal(NoteColor.Mint, board.NoteColorDraft);
    }

    [Fact]
    public async Task Wall_color_action_preserves_the_layout_and_follows_the_note_after_moving()
    {
        var board = await CreateBoardAsync();
        var note = board.Notes[0];
        var changed = false;
        board.Notes.CollectionChanged += (_, _) => changed = true;
        var command = board.ChangeNoteColorCommand;
        Assert.False(command.CanExecute((note, NoteColor.Butter)));
        Assert.False(command.CanExecute((new NoteItem(), NoteColor.Sky)));
        await ExecuteCommandAsync(command, (note, NoteColor.Sky), () => command.CanExecute((note, NoteColor.Butter)));
        Assert.False(changed);
        Assert.Equal(NoteColor.Sky, note.PaperColor);
        Assert.Equal("Sky", await ReadColorSettingAsync(note));
        await MoveAsync(board, note, 3);
        var after = await new NoteRepository(_database).GetActiveAsync();
        Assert.Equal(note.Id, after[^1].Id);
        Assert.Equal(NoteColor.Sky, after[^1].PaperColor);
        _filter.CurrentFilter = "Board";
        Assert.False(command.CanExecute((note, NoteColor.Sage)));
    }

    [Fact]
    public async Task Color_failure_rolls_back_the_note_and_leaves_the_editor_draft_available()
    {
        var board = await CreateBoardAsync();
        var note = board.Notes[0];
        var original = (note.Title, note.UpdatedAt, note.PaperColor);
        await ExecuteSqlAsync("CREATE TRIGGER deny_color BEFORE INSERT ON AppSettings BEGIN SELECT RAISE(ABORT, 'test'); END");
        await ExecuteCommandAsync(board.ChangeNoteColorCommand, (note, NoteColor.Sage));
        Assert.Equal(original, (note.Title, note.UpdatedAt, note.PaperColor));
        board.OpenNoteCommand.Execute(note);
        board.EditSpotlightCommand.Execute(null);
        board.NoteTitleDraft = "修改标题";
        board.NoteColorDraft = NoteColor.Rose;
        await ExecuteCommandAsync(board.SaveNoteCommand, null);
        Assert.True(board.IsNoteSpotlightEditing);
        Assert.True(board.HasUnsavedNoteChanges);
        Assert.Equal(NoteColor.Rose, board.NoteColorDraft);
        Assert.Equal(original, (note.Title, note.UpdatedAt, note.PaperColor));
        var stored = (await new NoteRepository(_database).GetActiveAsync())[0];
        Assert.Equal(original, (stored.Title, stored.UpdatedAt, stored.PaperColor));
    }

    [Fact]
    public async Task Failed_color_cleanup_cannot_delete_the_note()
    {
        await _database.InitializeAsync();
        var note = new NoteItem { Title = "保留", PaperColor = NoteColor.Coral };
        var repository = new NoteRepository(_database);
        await repository.UpsertAsync(note);
        await ExecuteSqlAsync("CREATE TRIGGER deny_cleanup BEFORE DELETE ON AppSettings BEGIN SELECT RAISE(ABORT, 'test'); END");
        await Assert.ThrowsAsync<SqliteException>(() => repository.DeleteAsync(note.Id));
        Assert.Equal(NoteColor.Coral, Assert.Single(await repository.GetActiveAsync()).PaperColor);
    }

    private async Task<string?> ReadColorSettingAsync(NoteItem note)
    {
        await using var connection = _database.CreateConnection();
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM AppSettings WHERE Key = $key";
        command.Parameters.AddWithValue("$key", $"NoteColor:{note.Id}");
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken) as string;
    }

    private async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = _database.CreateConnection();
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private async Task<BoardViewModel> CreateBoardAsync()
    {
        await _database.InitializeAsync();
        var notes = new NoteRepository(_database);
        var first = new NoteItem { Title = "泵房", Content = "周五复核", Tags = { "设备" }, SortOrder = 1 };
        await notes.UpsertRangeAsync([
            first,
            new NoteItem { Title = "厂区", SortOrder = 2 },
            new NoteItem { Title = "配管", SortOrder = 3 },
            new NoteItem { Title = "旧资料", IsArchived = true, ArchiveSectionId = ArchiveSection.DefaultId }
        ]);
        var attachments = new AttachmentRepository(_database);
        await attachments.AddRangeAsync([
            new AttachmentItem { OwnerId = first.Id, OwnerType = AttachmentOwnerType.Note, OriginalFileName = "P-001.dwg" }
        ]);
        var storage = new AttachmentStorageService();
        _filter.CurrentFilter = "Notes";
        var board = new BoardViewModel(new TaskRepository(_database), notes, attachments,
            new ArchiveSectionRepository(_database), storage, new AttachmentOrchestrator(storage, attachments),
            new NotificationService(), _filter, new DialogService(), new FilePickerService(), new ClipboardService());
        await board.InitializeWorkspaceAsync();
        board.Refresh();
        return board;
    }

    private static Task MoveAsync(BoardViewModel board, NoteItem note, int index) =>
        ExecuteCommandAsync(board.MoveCardCommand, new CardDropPayload(note, KanbanColumnKind.Notes, index));

    private static async Task ExecuteCommandAsync(RelayCommand command, object? parameter, Func<bool>? done = null)
    {
        Assert.True(command.CanExecute(parameter));
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, EventArgs args)
        {
            if (done?.Invoke() ?? command.CanExecute(parameter)) completed.TrySetResult();
        }
        command.CanExecuteChanged += OnChanged;
        try
        {
            command.Execute(parameter);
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
        {
            SqliteConnection.ClearPool(connection);
        }
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
