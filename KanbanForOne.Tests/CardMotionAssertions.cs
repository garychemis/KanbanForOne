using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KanbanForOne.Controls;
using KanbanForOne.Models;
using KanbanForOne.Services;
using KanbanForOne.ViewModels;
using TaskStatus = KanbanForOne.Models.TaskStatus;

namespace KanbanForOne.Tests;

internal static class CardMotionAssertions
{
    private const int Rows = 300;

    public static void Verify(MainWindow window, MainWindowViewModel vm, Action pump,
        Action<FrameworkElement, string> savePreview)
    {
        var board = vm.Board;
        var lanes = new[] { board.TodoTasks, board.DoingTasks, board.BlockedTasks, board.DoneTasks };
        var columns = Descendants<KanbanColumnControl>(window)
            .Where(c => c.IsVisible && c.ColumnKind != KanbanColumnKind.Notes)
            .OrderBy(c => c.ColumnKind).ToArray();
        var lists = columns
            .Select(c => Assert.IsType<ListBox>(c.FindName("CardItems"))).ToArray();
        Assert.Equal(lanes.Length, lists.Length);
        try
        {
            // Only the visible projections get sample data. No commands or repository writes.
            string[] titles = ["核对设备布置图", "整理校审意见", "确认支架材料清单", "复核通道净宽", "更新交付目录"];
            for (int i = 0; i < lanes.Length; i++)
            {
                lanes[i].Clear();
                for (int row = 0; row < Rows; row++)
                {
                    var task = new TaskItem
                    {
                        Title = $"{titles[(row + i) % titles.Length]} · {i + 1}{row + 1:000}",
                        Status = (TaskStatus)i,
                        StartDate = DateTime.Today,
                        EndDate = DateTime.Today.AddDays(1 + row % 5),
                        Priority = row % 5 == 1 ? TaskPriority.High : TaskPriority.Medium,
                        Description = row % 3 == 0 ? "按最新版本核对变更点，补充会签记录。" : ""
                    };
                    task.Tags.Add($"P-2026-{row % 9 + 1:000}");
                    lanes[i].Add(task);
                }
            }
            pump();
            savePreview(window, "Board-motion-dense");

            // Give one offscreen sample a different phase to detect stale paint on a recycled card.
            lanes[0][Rows / 3].Status = TaskStatus.Blocked;
            var samples = new List<object>();
            foreach (int row in new[] { 0, Rows - 1, Rows / 3, 2 * Rows / 3, 0 })
            {
                var timer = Stopwatch.StartNew();
                foreach (var list in lists) list.ScrollIntoView(list.Items[row]);
                pump();
                window.UpdateLayout();
                timer.Stop();
                var counts = new int[lists.Length];
                for (int i = 0; i < lists.Length; i++)
                {
                    var list = lists[i];
                    Assert.Equal(Rows, list.Items.Count);
                    counts[i] = Descendants<TaskCardControl>(list).Count();
                    Assert.InRange(counts[i], 1, Rows / 3);
                    var task = lanes[i][row];
                    var card = CardAt(list, row);
                    Assert.Same(task, card.DataContext);
                    Assert.Equal(task.Title, AutomationProperties.GetName(card));
                    var key = task.Status == TaskStatus.Blocked
                        ? "BlockedCardBackgroundBrush" : $"Task{task.Status}BackgroundBrush";
                    var body = Assert.IsType<Border>(card.FindName("CardBorder"));
                    Assert.Equal(Assert.IsType<SolidColorBrush>(window.FindResource(key)).Color,
                        Assert.IsType<SolidColorBrush>(body.Background).Color);
                }
                samples.Add(new { row, realizedCardsPerLane = counts, scrollAndLayoutMs = timer.Elapsed.TotalMilliseconds });
            }

            var active = lists.Take(3).Select(list => CardAt(list, 0)).ToArray();
            int sizeChanges = 0;
            void OnSizeChanged(object sender, SizeChangedEventArgs args) => sizeChanges++;
            var watched = active.Concat(lists.Take(3).Select(list => CardAt(list, 1)))
                .Concat<FrameworkElement>(active.Select(c => Assert.IsType<Border>(c.FindName("CardBorder")))).ToArray();
            var initial = watched.Select(GeometryOf).ToArray();
            var mouseOver = active.Select(c => c.IsMouseOver).ToArray();
            foreach (var element in watched) element.SizeChanged += OnSizeChanged;
            try
            {
                foreach (bool hover in new[] { true, false, true, false })
                {
                    foreach (var card in active)
                    {
                        Hover(card, hover);
                    }
                    pump();
                    window.UpdateLayout();
                    Assert.Equal(initial, watched.Select(GeometryOf).ToArray());
                }
                Assert.Equal(0, sizeChanges);
            }
            finally
            {
                foreach (var element in watched) element.SizeChanged -= OnSizeChanged;
                for (int i = 0; i < active.Length; i++)
                    Hover(active[i], mouseOver[i]);
            }

            VerifyThemeWhileRaised(active[1], vm.Settings.Theme, pump);
            VerifyDragFeedback(window, active[0], columns[1], pump, savePreview);
            var completed = CardAt(lists[3], 0);
            completed.PlayLanding();
            var seal = (ScaleTransform)completed.FindName("SealScale");
            Assert.Equal(SystemParameters.ClientAreaAnimation, seal.HasAnimatedProperties);
            Assert.Same(((Border)completed.FindName("CardBorder")).RenderTransform,
                ((Border)completed.FindName("PaperEdge")).RenderTransform);
            var directory = Environment.GetEnvironmentVariable("KANBAN_UI_PREVIEW_DIR");
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, "Board-motion-metrics.json"),
                    JsonSerializer.Serialize(new { taskCount = Rows * lists.Length, animations = SystemParameters.ClientAreaAnimation,
                        samples, hoverSizeChanges = sizeChanges },
                        new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        finally
        {
            board.Refresh(refreshCalendar: false);
            pump();
        }
    }

    private static void Hover(TaskCardControl card, bool hover)
    {
        CardHoverAssertions.SetMouseOver(card, hover);
        card.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
        {
            RoutedEvent = hover ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent
        });
    }

    private static void VerifyThemeWhileRaised(TaskCardControl card, ThemeService theme, Action pump)
    {
        var over = card.IsMouseOver;
        var previous = theme.CurrentTheme;
        Hover(card, true);
        var side = (Border)card.FindName("PaperSide");
        var outline = (Border)card.FindName("CardOutline");
        var edgeInk = Assert.IsType<SolidColorBrush>(side.Background);
        var outlineInk = Assert.IsType<SolidColorBrush>(outline.BorderBrush);
        var previousColor = edgeInk.Color;
        try
        {
            foreach (var mode in new[] { AppTheme.Dark, AppTheme.Light })
            {
                theme.SetTheme(mode, persist: false);
                pump();
                Assert.Same(edgeInk, side.Background);
                Assert.Same(outlineInk, outline.BorderBrush);
                Assert.Same(card.FindResource("TaskDoingBorderBrush"), edgeInk);
                Assert.Same(card.FindResource("TaskDoingAccentBrush"), outlineInk);
                if (mode != previous) Assert.NotEqual(previousColor, edgeInk.Color);
            }
        }
        finally
        {
            Hover(card, over);
            if (previous != theme.CurrentTheme) theme.SetTheme(previous, persist: false);
        }
    }

    private static void VerifyDragFeedback(MainWindow window, TaskCardControl card, KanbanColumnControl destination,
        Action pump, Action<FrameworkElement, string> savePreview)
    {
        var host = Assert.IsAssignableFrom<UIElement>(window.Content);
        var layer = AdornerLayer.GetAdornerLayer(host);
        Assert.NotNull(layer);
        var body = (Border)card.FindName("CardBorder");
        var outline = (Border)card.FindName("CardOutline");
        var depth = (TranslateTransform)card.FindName("PaperDepth");
        var wasOver = card.IsMouseOver;
        Hover(card, true);
        pump();
        Assert.Null(outline.Background);
        var rim = Assert.IsType<SolidColorBrush>(outline.BorderBrush);
        Assert.True((double)outline.GetAnimationBaseValue(UIElement.OpacityProperty) > 0);
        var tab = (ScaleTransform)card.FindName("TabScale");
        Assert.Equal(SystemParameters.ClientAreaAnimation, (double)tab.GetAnimationBaseValue(ScaleTransform.ScaleYProperty) > 1);
        var lift = (TranslateTransform)card.FindName("LiftTransform");
        Assert.Equal(SystemParameters.ClientAreaAnimation ? -3d : 0d,
            lift.GetAnimationBaseValue(TranslateTransform.YProperty));
        Assert.Equal(2d, (double)depth.GetAnimationBaseValue(TranslateTransform.YProperty)
                         + (double)lift.GetAnimationBaseValue(TranslateTransform.YProperty));
        for (int i = 0; i < 250; i++)
            card.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseMoveEvent });
        Assert.Same(rim, outline.BorderBrush);
        Assert.True(card.IsMeasureValid && card.IsArrangeValid);
        Hover(card, false);
        Assert.Equal(0d, outline.GetAnimationBaseValue(UIElement.OpacityProperty));
        Assert.Equal(2d, depth.GetAnimationBaseValue(TranslateTransform.YProperty));
        Assert.Equal(1d, tab.GetAnimationBaseValue(ScaleTransform.ScaleYProperty));
        var ghost = new DragGhostAdorner(host, body, new Point(48, 35));
        var line = (Grid)destination.FindName("DropIndicator");
        var area = (Grid)destination.FindName("DropArea");
        var list = (ListBox)destination.FindName("CardItems");
        var second = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(1));
        var gap = second.TranslatePoint(new Point(), area).Y - 2;
        try
        {
            layer.Add(ghost);
            body.Opacity = .32;
            destination.ShowDropIndicator(gap);
            pump();
            window.UpdateLayout();
            var start = area.PointToScreen(new Point(-270, gap));
            for (int i = 0; i < 250; i++)
            {
                ghost.UpdatePositionFromScreen(start + new Vector(i, 0));
                destination.ShowDropIndicator(gap + i % 4);
            }
            Assert.True(ghost.IsArrangeValid && list.IsArrangeValid && card.IsMeasureValid);
            var visual = Assert.IsType<DrawingVisual>(VisualTreeHelper.GetChild(ghost, 0));
            var grip = visual.Transform.Transform(new Point(48, 35));
            Assert.InRange((grip - host.PointFromScreen(start + new Vector(249, 0))).Length, 0, 1);
            var layers = visual.Drawing.Children;
            var snapshot = Assert.IsAssignableFrom<BitmapSource>(Assert.Single(layers.OfType<ImageDrawing>()).ImageSource);
            var paperInk = Assert.IsType<SolidColorBrush>(layers.OfType<GeometryDrawing>().Last().Brush);
            Assert.Equal(((SolidColorBrush)body.BorderBrush).Color, paperInk.Color);
            Assert.True(paperInk.IsFrozen);
            var pixel = new byte[4];
            snapshot.CopyPixels(new Int32Rect(snapshot.PixelWidth / 2, snapshot.PixelHeight / 2, 1, 1), pixel, 4, 0);
            Assert.True(snapshot.IsFrozen && pixel[3] > 240, "The drag surface must contain the task, including its opaque paper.");
            Assert.Equal(Visibility.Visible, line.Visibility);
            var offset = (TranslateTransform)line.RenderTransform;
            Assert.InRange(offset.Y + line.Height / 2, gap - 1, gap + 1);
            savePreview(window, "Board-motion-drag");
        }
        finally
        {
            layer.Remove(ghost);
            CardDragDropSession.NotifyEnded();
            body.Opacity = 1;
            Hover(card, wasOver);
        }
        Assert.Equal(Visibility.Hidden, line.Visibility);
        Assert.True(second.RenderTransform.Value.IsIdentity);
        Assert.DoesNotContain(layer.GetAdorners(host) ?? [], a => a is DragGhostAdorner);
        var original = destination.DropCommand;
        var items = Assert.IsType<System.Collections.ObjectModel.ObservableCollection<TaskItem>>(list.ItemsSource);
        var moving = items[0];
        try
        {
            // Exercise the post-layout handoff without using the repository or the OS pointer.
            destination.SetCurrentValue(KanbanColumnControl.DropCommandProperty,
                new RelayCommand(_ => items.Move(0, 1)));
            destination.CommitDrop(new CardDropPayload(moving, destination.ColumnKind, 2));
            pump();
            var target = CardAt(list, 1);
            Assert.Same(moving, target.DataContext);
            Assert.Equal(SystemParameters.ClientAreaAnimation, ((Border)target.FindName("LandingRim")).HasAnimatedProperties);
        }
        finally
        {
            destination.SetCurrentValue(KanbanColumnControl.DropCommandProperty, original);
        }
    }

    private static (Size, Size, Rect) GeometryOf(FrameworkElement element)
        => (element.DesiredSize, element.RenderSize, LayoutInformation.GetLayoutSlot(element));

    private static TaskCardControl CardAt(ListBox list, int row)
    {
        var container = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(row));
        return Assert.Single(Descendants<TaskCardControl>(container));
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            else foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
