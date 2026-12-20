using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KanbanForOne.Models;
using KanbanForOne.ViewModels;

namespace KanbanForOne.Controls;

public partial class WorkHourSummaryView : UserControl
{
    public WorkHourSummaryView()
    {
        InitializeComponent();
    }

    private void OnSummaryMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1) OpenSummaryRow(e);
    }

    private void OnSummaryKeyDown(object sender, KeyEventArgs e)
    {
        if (!e.IsRepeat && e.Key is Key.Enter or Key.Space) OpenSummaryRow(e);
    }

    private void OpenSummaryRow(RoutedEventArgs e)
    {
        // 只响应实际命中的行，表头排序和滚动条不能打开上次选中的记录。
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(SummaryGrid, source) is not DataGridRow { Item: WorkHourSummaryItem summary } ||
            SummaryGrid.DataContext is not WorkHourSummaryViewModel vm ||
            !vm.OpenSummaryCommand.CanExecute(summary)) return;

        e.Handled = true;
        vm.OpenSummaryCommand.Execute(summary);
    }
}
