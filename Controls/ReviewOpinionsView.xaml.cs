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

    private void OnReviewDatePreviewKeyDown(object sender, KeyEventArgs e)
    {
        // DatePicker 在失焦时提交手输日期，先提交再由页面的 Ctrl+S 执行保存。
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) ContentInput.Focus();
    }

    private void OnReviewDateValidationError(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        // 输入无效时禁止沿用上一次的日期保存。
        ReviewDateInput.SetCurrentValue(DatePicker.SelectedDateProperty, null);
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
