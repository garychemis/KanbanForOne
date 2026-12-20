using System.Windows;
using System.Windows.Controls;

namespace KanbanForOne.Controls;

public partial class TopNavControl : UserControl
{
    public TopNavControl()
    {
        InitializeComponent();
    }

    private void OnTitleBarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        // Reserve notification space even when the message is hidden, so the tabs never move on arrival.
        const double noticeWidth = 108;
        var available = e.NewSize.Width - Brand.ActualWidth - TitleTools.ActualWidth - noticeWidth;
        var content = PageTabs.Children.Cast<Button>().Sum(tab =>
            tab.DesiredSize.Width - tab.Padding.Left - tab.Padding.Right);
        var inset = Math.Clamp(Math.Floor((available - content) / (2 * PageTabs.Children.Count)), 4, 13);
        foreach (Button tab in PageTabs.Children)
            tab.Padding = new Thickness(inset, 0, inset, 0);
    }

    private void OpenTools(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);

        if (window is not null)
        {
            window.WindowState = WindowState.Minimized;
        }
    }

    private void OnMaximizeClick(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);

        if (window is not null)
        {
            window.WindowState = window.WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Window.GetWindow(this)?.Close();
    }
}
