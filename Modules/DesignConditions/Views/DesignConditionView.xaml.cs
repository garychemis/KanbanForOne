using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Modules.DesignConditions.ViewModels;

namespace KanbanForOne.Modules.DesignConditions.Views;

public partial class DesignConditionView : UserControl
{
    public DesignConditionView()
    {
        InitializeComponent();
        // DataGridColumn 不继承 DataContext，直接绑定列标题以保持显示与读屏名称一致。
        BindingOperations.SetBinding(ReceiverColumn, DataGridColumn.HeaderProperty,
            new Binding($"DataContext.{nameof(DesignConditionViewModel.ReceiverLabel)}") { Source = this });
    }

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || sender is not DataGrid grid ||
            e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(grid, source) is not DataGridRow row) return;
        OpenRow(grid, row.Item, e);
    }

    private void OnListPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is DataGrid { SelectedItem: { } entry } grid)
            OpenRow(grid, entry, e);
    }

    private static void OpenRow(DataGrid grid, object entry, RoutedEventArgs e)
    {
        var command = (grid.DataContext, entry) switch
        {
            (DesignConditionViewModel conditions, DesignConditionEntry) => conditions.OpenCommand,
            (DrawingRecordsViewModel drawings, DrawingRecord) => drawings.OpenCommand,
            _ => null
        };
        if (command?.CanExecute(entry) != true) return;
        e.Handled = true;
        command.Execute(entry);
    }
}
