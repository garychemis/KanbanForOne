using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using KanbanForOne.Modules.DesignConditions.ViewModels;

namespace KanbanForOne.Modules.DesignConditions.Views;

public partial class DrawingSpecificationEditor : UserControl
{
    public DrawingSpecificationEditor() => InitializeComponent();

    private void OnAddDrawingRowClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not DrawingSpecificationEditorViewModel editor) return;
        var row = editor.AddDrawingRow();
        DrawingGrid.ScrollIntoView(row);
        Dispatcher.BeginInvoke(() =>
        {
            if (!IsLoaded || !DrawingGrid.Items.Contains(row)) return;
            if (DrawingGrid.Columns[0].GetCellContent(row) is not ContentPresenter presenter ||
                presenter.ContentTemplate?.FindName("SizePicker", presenter) is not ComboBox picker) return;
            picker.Focus();
            picker.IsDropDownOpen = true;
        }, DispatcherPriority.Input);
    }

    private void OnDrawingCountPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (sender is TextBox textBox)
        {
            e.Handled = !IsPositiveIntegerEdit(textBox, e.Text);
        }
    }

    private void OnDrawingCountPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (sender is not TextBox textBox ||
            !e.DataObject.GetDataPresent(DataFormats.UnicodeText) ||
            e.DataObject.GetData(DataFormats.UnicodeText) is not string pastedText ||
            !IsPositiveIntegerEdit(textBox, pastedText))
        {
            e.CancelCommand();
        }
    }

    private static bool IsPositiveIntegerEdit(TextBox textBox, string insertedText)
    {
        var currentText = textBox.Text ?? string.Empty;
        var proposedText = currentText.Remove(textBox.SelectionStart, textBox.SelectionLength)
            .Insert(textBox.SelectionStart, insertedText);
        if (proposedText.Length == 0) return true;
        if (proposedText.Any(character => character is < '0' or > '9')) return false;
        return int.TryParse(proposedText, out var value) && value > 0;
    }
}
