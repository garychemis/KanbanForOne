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
        // Ctrl+S 时也先让日期输入框提交手工输入的文本。
        if (Specifications.IsKeyboardFocusWithin) SaveButton.Focus();
        if (_editor.TrySave()) DialogResult = true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Specifications.AddRowAndFocus();
        }
        else if (e.Key == Key.S)
        {
            e.Handled = true;
            OnSaveClick(sender, e);
        }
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
