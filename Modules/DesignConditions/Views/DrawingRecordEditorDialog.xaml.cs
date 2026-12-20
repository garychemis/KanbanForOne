using System.Windows;
using System.Windows.Input;
using KanbanForOne.Modules.DesignConditions.ViewModels;

namespace KanbanForOne.Modules.DesignConditions.Views;

public partial class DrawingRecordEditorDialog : Window
{
    private readonly DrawingRecordEditorViewModel _editor;

    public DrawingRecordEditorDialog(DrawingRecordEditorViewModel vm)
    {
        InitializeComponent();
        _editor = vm;
        DataContext = vm;
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_editor.TrySave()) DialogResult = true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.S || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        OnSaveClick(sender, e);
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (_editor.RequestDelete()) DialogResult = true;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
}
