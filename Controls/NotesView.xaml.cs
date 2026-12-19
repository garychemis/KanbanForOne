using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using KanbanForOne.Converters;
using KanbanForOne.Models;
using KanbanForOne.ViewModels;

namespace KanbanForOne.Controls;

public partial class NotesView : UserControl
{
    private int _wallColumns = 4;

    public NotesView()
    {
        InitializeComponent();
        InitializeReordering();
    }

    private void OnWallSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _wallColumns = Math.Max(1, (int)(e.NewSize.Width / 252));
        Tiles.Tag = _wallColumns;
    }

    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        if (DataContext is BoardViewModel vm) vm.NoteSearchText = string.Empty;
    }

    private void OnPaperMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || menu.PlacementTarget is not NoteCardControl { DataContext: NoteItem note } ||
            DataContext is not BoardViewModel vm) return;
        menu.Items.Clear();
        foreach (var option in NoteColorBrushConverter.Choices)
        {
            var item = new MenuItem { DataContext = option, Header = option.Name, IsChecked = option.Color == note.PaperColor };
            item.Click += (_, _) =>
            {
                var choice = (note, option.Color);
                if (vm.ChangeNoteColorCommand.CanExecute(choice)) vm.ChangeNoteColorCommand.Execute(choice);
            };
            menu.Items.Add(item);
        }
    }

    private void CreateNote(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || DataContext is not BoardViewModel vm ||
            Window.GetWindow(this)?.Content is not FrameworkElement host) return;

        var bounds = button.TransformToAncestor(host).TransformBounds(new Rect(button.RenderSize));
        var payload = new CardCreatePayload(KanbanColumnKind.Notes, bounds, host.RenderSize);
        if (!vm.CreateNoteCommand.CanExecute(payload)) return;
        vm.CreateNoteCommand.Execute(payload);
    }

    private void OnTileKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not NoteCardControl { DataContext: NoteItem item } ||
            DataContext is not BoardViewModel vm || Keyboard.Modifiers != ModifierKeys.Control ||
            !string.IsNullOrWhiteSpace(vm.NoteSearchText)) return;

        var step = e.Key switch
        {
            Key.Left => -1, Key.Right => 1,
            Key.Up => -_wallColumns, Key.Down => _wallColumns,
            _ => 0
        };
        if (step == 0) return;
        e.Handled = true;
        var index = vm.Notes.IndexOf(item);
        var next = index + step;
        if (index < 0 || next < 0 || next >= vm.Notes.Count) return;
        var drop = new CardDropPayload(item, KanbanColumnKind.Notes, StickerSlots.InsertionGap(index, next));
        if (!vm.MoveCardCommand.CanExecute(drop)) return;
        vm.MoveCardCommand.Execute(drop);
        Dispatcher.InvokeAsync(() =>
        {
            if (Tiles.ItemContainerGenerator.ContainerFromItem(item) is ContentPresenter presenter)
            {
                presenter.BringIntoView();
                if (SystemParameters.ClientAreaAnimation) SettleNote(item, default);
                presenter.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
        }, DispatcherPriority.Loaded);
    }
}
