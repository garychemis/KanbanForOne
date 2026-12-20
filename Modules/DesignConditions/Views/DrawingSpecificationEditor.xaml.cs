using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KanbanForOne.Modules.DesignConditions.ViewModels;

namespace KanbanForOne.Modules.DesignConditions.Views;

public partial class DrawingSpecificationEditor : UserControl
{
    public DrawingSpecificationEditor() => InitializeComponent();

    private void OnEditorChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var project = e.NewValue is DrawingRecordEditorViewModel;
        NameColumn.Visibility = SignedDateColumn.Visibility = IssueDateColumn.Visibility =
            project ? Visibility.Visible : Visibility.Collapsed;
        CountColumn.Width = new DataGridLength(project ? 98 : 130);
        FoldedColumn.Width = new DataGridLength(project ? 84 : 130);
        ActionColumn.Width = new DataGridLength(project ? 74 : 92);
        GridTitle.Text = project ? "图纸明细" : "图纸量 *";
        RowUnit.Text = project ? " 项图纸  ·  " : " 种规格  ·  ";
        AddRowButton.Content = project ? "＋ 添加图纸" : "＋ 添加规格";
        AddRowButton.ToolTip = project ? "在本项目下添加一行图纸（Ctrl+Enter）" : null;
        AutomationProperties.SetName(AddRowButton, project ? "添加图纸" : "添加图幅规格");
        AutomationProperties.SetName(DrawingGrid, project ? "项目图纸明细" : "图幅和数量明细");
    }

    private void OnClearDateClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DatePicker picker })
            picker.SetCurrentValue(DatePicker.SelectedDateProperty, null);
    }

    private void OnDrawingGridSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Border 的 ClipToBounds 只按矩形裁剪，表头和滚动区域需沿内侧圆角裁剪。
        var radius = Math.Max(0, DrawingGridFrame.CornerRadius.TopLeft - DrawingGridFrame.BorderThickness.Left);
        DrawingGrid.Clip = new RectangleGeometry(new Rect(e.NewSize), radius, radius);
    }

    private void OnAddDrawingRowClick(object sender, RoutedEventArgs e) => AddRowAndFocus();

    internal void AddRowAndFocus()
    {
        if (DataContext is not DrawingSpecificationEditorViewModel editor) return;
        var row = editor.AddDrawingRow();
        var column = editor is DrawingRecordEditorViewModel ? NameColumn : SizeColumn;
        DrawingGrid.ScrollIntoView(row, column);
        Dispatcher.BeginInvoke(() =>
        {
            if (!IsLoaded || !DrawingGrid.Items.Contains(row)) return;
            if (column.GetCellContent(row) is not ContentPresenter presenter) return;
            if (column == NameColumn)
            {
                (presenter.ContentTemplate?.FindName("DrawingNameInput", presenter) as TextBox)?.Focus();
            }
            else if (presenter.ContentTemplate?.FindName("SizePicker", presenter) is ComboBox picker)
            {
                picker.Focus();
                picker.IsDropDownOpen = true;
            }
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
