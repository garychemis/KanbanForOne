using System.Windows.Controls;
using System.Windows.Input;
using KanbanForOne.Models;
using KanbanForOne.ViewModels;

namespace KanbanForOne.Controls;

public partial class ReviewOpinionsView : UserControl
{
    public ReviewOpinionsView()
    {
        InitializeComponent();
    }

    private void OnHistoryKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Space) || e.OriginalSource is not TreeViewItem item) return;

        e.Handled = true;
        if (e.IsRepeat) return;
        if (item.DataContext is ReviewOpinion opinion && DataContext is ReviewOpinionsViewModel viewModel)
            viewModel.OpenCommand.Execute(opinion);
        else if (item.HasItems)
            item.SetCurrentValue(TreeViewItem.IsExpandedProperty, !item.IsExpanded);
    }
}
