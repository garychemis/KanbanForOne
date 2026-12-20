using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KanbanForOne.Controls;
using KanbanForOne.Models;
using KanbanForOne.ViewModels;
using KanbanForOne.Modules.DesignConditions.Models;
using KanbanForOne.Modules.DesignConditions.Data;
using KanbanForOne.Modules.DesignConditions.Repositories;
using KanbanForOne.Modules.DesignConditions.Services;
using KanbanForOne.Modules.DesignConditions.Views;
using KanbanForOne.Modules.DesignConditions.ViewModels;
using KanbanForOne.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace KanbanForOne.Tests;

/// <summary>
/// 工作区、编辑弹窗、亮暗切换与卡片悬停的 UI 冒烟测试（STA）。
/// WPF Application 在同一 AppDomain 只能实例化一次，各项验证
/// 必须在同一条 STA 线程、同一个窗口实例中依次完成。
/// 依赖桌面会话（WPF 渲染），在无头 CI 中会失败。
/// </summary>
public sealed class UiSmokeTests
{
    private static Exception? _threadException;
    private static string _result = string.Empty;
    private static string _previewPrefix = string.Empty;

    [Fact]
    public void Archive_and_summary_pages_render()
    {
        var thread = new Thread(Run) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)), "STA thread timed out");
        if (_threadException is not null)
        {
            throw new Exception("STA thread failed", _threadException);
        }

        Assert.Equal("ALL OK", _result);
    }

    private static void Run()
    {
        _threadException = null;
        _result = string.Empty;
        string? dataDir = null;
        try
        {
            // 清理测试输出目录下的数据，保证每次测试从干净数据库启动
            // 防御：确认目标路径位于测试输出目录内，避免误删仓库数据
            var baseDir = Path.GetFullPath(AppContext.BaseDirectory);
            dataDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "data"));
            Assert.True(
                dataDir.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase),
                "测试数据目录必须位于测试输出目录内");
            if (Directory.Exists(dataDir))
            {
                Directory.Delete(dataDir, recursive: true);
            }

            App.BuildServiceProvider();
            // This suite constructs its own window. Running App.OnStartup here as
            // well would create a second window and take the production mutex.
            // The real startup path is tested in the isolated cold-start probe.
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            foreach (var dictionary in new[] { "LightPalette", "KanbanTheme", "DrawerStyles", "ModernControls" })
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri($"/KanbanForOne;component/Styles/{dictionary}.xaml", UriKind.RelativeOrAbsolute)
                });
            App.Services.GetRequiredService<ThemeService>().Initialize(app);
            App.Services.GetRequiredService<ThemeService>().SetTheme(AppTheme.Light, persist: false);
            CardHoverAssertions.Verify();
            VerifyDesignConditionDrawingGridStyles();

            // The theme, notifications and window share the initialized container.
            var notifications = App.Services.GetRequiredService<NotificationService>();
            var window = new MainWindow();
            window.Show();
            DoEvents();

            var vm = (MainWindowViewModel)window.DataContext;
            var boardView = FindVisualChild<BoardView>(window);
            Assert.NotNull(boardView);
            var summaryView = FindVisualChild<WorkHourSummaryView>(window);
            Assert.NotNull(summaryView);
            var calendarView = FindVisualChild<CalendarView>(window);
            Assert.NotNull(calendarView);
            var designConditionView = FindVisualChild<DesignConditionView>(window);
            Assert.NotNull(designConditionView);

            // 0) 等待应用初始化完成（默认归档分区已加载）
            WaitUntil(() => vm.Board.ArchiveSections.Count >= 1, timeoutMilliseconds: 10000);

            VerifyArchivePage(vm, boardView);
            VerifySummaryPage(vm, summaryView);
            VerifySummaryEditing(window, vm, summaryView);
            VerifyCalendarChipRefresh(vm, calendarView);
            VerifyDesignConditionPageAndCalendar(vm, designConditionView, calendarView);
            VerifyConditionRowActivation(vm, designConditionView);
            VerifyReviewOpinions(window, vm);
            VerifyUnifiedBackupRoundTrip();
            VerifyReviewTree(window, vm);
            VerifySchemePicker(window, vm);
            CardMotionAssertions.Verify(window, vm, DoEvents, SavePreview);
            VerifyWorkspaceLayout(window, vm, notifications);
            VerifyEditors(window, vm);
            SaveCardPalettePreview();
            SaveModuleCardPreview(calendarView);
            VerifyThemeSwitching(window, vm, calendarView);
            VerifyConditionReviewScenarios(window, vm, designConditionView);

            window.Close();
            app.Shutdown();
            _result = "ALL OK";
        }
        catch (Exception ex)
        {
            _threadException = ex;
        }
        finally
        {
            try { Application.Current?.Shutdown(); } catch { }
            SqliteConnection.ClearAllPools();
            if (dataDir is not null && Directory.Exists(dataDir))
            {
                try { Directory.Delete(dataDir, recursive: true); } catch { }
            }
        }
    }

    private static void VerifyDesignConditionDrawingGridStyles()
    {
        var resources = new ResourceDictionary
        {
            Source = new Uri(
                "/KanbanForOne;component/Modules/DesignConditions/Views/DesignConditionControlStyles.xaml",
                UriKind.RelativeOrAbsolute)
        };

        Assert.IsType<SolidColorBrush>(Application.Current.FindResource("ConditionDrawingAlternateRowBrush"));
        Assert.IsType<Style>(resources["ConditionDrawingGridChromeStyle"]);
        Assert.IsType<Style>(resources["ConditionDrawingDeleteButtonStyle"]);
    }

    private static void VerifyWorkspaceLayout(MainWindow window, MainWindowViewModel vm, NotificationService notifications)
    {
        Assert.Equal(WindowStyle.None, window.WindowStyle);
        var nav = FindVisualChild<TopNavControl>(window)!;
        const string message = "界面验证通知";
        foreach (var width in new[] { 1100d, 1512d, 1920d })
        {
            window.Width = width;
            window.Height = width == 1100 ? 720 : 900;
            Point[]? labelPositions = null;
            foreach (var page in new[] { "Board", "Notes", "Calendar", "WorkHourSummary", "DesignConditions", "ReviewOpinions", "Archived", "Backup", "Settings", "About" })
            {
                vm.ChangeFilterCommand.Execute(page);
                notifications.Notify(message);
                DoEvents();
                window.UpdateLayout();
                Assert.Equal(page == "Archived" ? "Board" : page, vm.ActivePage);
                var positions = VerifyTopNavigation(nav, vm.ActivePage, message);
                labelPositions ??= positions;
                Assert.Equal(labelPositions, positions);
                var close = FindButtons(window).Single(button =>
                    System.Windows.Automation.AutomationProperties.GetName(button) == "关闭");
                var bounds = close.TransformToAncestor(window).TransformBounds(new Rect(close.RenderSize));
                Assert.True(bounds.Right <= window.ActualWidth && bounds.Left >= 0,
                    $"{page}: close button is outside the window at {width}px");
                if (page == "ReviewOpinions")
                {
                    var view = FindVisualChild<ReviewOpinionsView>(window)!;
                    var save = (Button)view.FindName("SaveButton");
                    Assert.True(save.TransformToAncestor(window).TransformBounds(new Rect(save.RenderSize)).Bottom <= window.ActualHeight);
                    Assert.True(((TextBox)view.FindName("ContentInput")).ActualHeight > 180);
                    Assert.True(IsVisibleText(view, "P-2026-018"));
                }
                if (page == "About" && width == 1100)
                {
                    var about = FindVisualChild<AboutView>(window)!;
                    var email = Assert.Single(FindVisualChildren<TextBlock>(about)
                        .SelectMany(text => text.Inlines.OfType<System.Windows.Documents.Hyperlink>()));
                    Assert.Equal("mailto:pipingcalculator@163.com", email.NavigateUri.OriginalString);
                    Assert.True(IsVisibleText(about, "联系邮箱"));
                    Assert.False(IsVisibleText(about, "其他作品"));
                }
                if (page == "Board")
                {
                    var column = FindVisualChild<KanbanColumnControl>(window)!;
                    var board = FindVisualChild<BoardView>(window)!;
                    Assert.True(column.ActualHeight <= board.ActualHeight,
                        "Board columns must fit the available vertical space");
                    if (width == 1920)
                        Assert.True(column.ActualWidth > 280, "Columns should expand on a wide workspace");
                    if (width == 1100)
                    {
                        var scroll = (ScrollViewer)board.FindName("BoardScrollViewer");
                        Assert.Equal(0, scroll.ScrollableWidth);
                        var lanes = FindVisualChildren<KanbanColumnControl>(board).Where(l => l.IsVisible).ToList();
                        Assert.Equal(4, lanes.Count);
                        Assert.All(lanes, lane =>
                        {
                            var rect = lane.TransformToAncestor(window).TransformBounds(new Rect(lane.RenderSize));
                            Assert.True(lane.IsVisible && rect.Left >= 0 && rect.Right <= window.ActualWidth);
                        });
                        board.Width = 950;
                        window.UpdateLayout();
                        scroll.ScrollToRightEnd();
                        DoEvents();
                        Assert.True(scroll.HorizontalOffset > 0);
                        Assert.True(lanes[^1].TransformToAncestor(board).TransformBounds(new Rect(lanes[^1].RenderSize)).Right <= board.ActualWidth);
                        board.ClearValue(FrameworkElement.WidthProperty);
                        scroll.ScrollToLeftEnd();
                        window.UpdateLayout();
                    }
                }
                if (page == "Calendar" && width == 1100)
                {
                    var count = FindElementsByText(window, "条 1").OfType<TextBlock>().FirstOrDefault();
                    Assert.NotNull(count);
                    Assert.True(count.IsVisible, "A compact calendar day must retain its design-condition count");
                    var countBounds = count.TransformToAncestor(window).TransformBounds(new Rect(count.RenderSize));
                    Assert.True(countBounds.Bottom <= window.ActualHeight, "Calendar summaries must fit the short window");
                }
                SavePreview(window, $"{page}-{width:0}");
            }
        }
    }

    private static Point[] VerifyTopNavigation(TopNavControl nav, string activePage, string message)
    {
        Rect Bounds(FrameworkElement element) =>
            element.TransformToAncestor(nav).TransformBounds(new Rect(element.RenderSize));

        var tabs = ((StackPanel)nav.FindName("PageTabs")).Children.Cast<Button>().ToArray();
        var notice = (Border)nav.FindName("Notice");
        var tools = (StackPanel)nav.FindName("TitleTools");
        Assert.Equal(new[] { "Board", "Notes", "Calendar", "WorkHourSummary", "DesignConditions", "ReviewOpinions" },
            tabs.Select(tab => tab.CommandParameter as string));
        var selected = nav.FindResource("TopNavSelectedBrush");
        var current = Assert.Single(tabs.Concat(FindButtons(tools)), button => ReferenceEquals(button.Background, selected));
        if (activePage is "Backup" or "About")
            Assert.Same(nav.FindName("MoreTools"), current);
        else
            Assert.Equal(activePage, current.CommandParameter);

        var right = 0d;
        foreach (var item in tabs.Cast<FrameworkElement>().Append(notice).Append(tools))
        {
            var rect = Bounds(item);
            Assert.True(item.IsVisible && rect.Width > 0 && rect.Left >= right - 0.01 && rect.Right <= nav.ActualWidth + 0.01,
                $"{activePage} at {nav.ActualWidth} DIP: {item} bounds {rect}, previous right edge {right}");
            right = rect.Right;
        }

        // A trimmed TextBlock still reports its full Text and IsVisible. Measure the untrimmed run at the current DPI.
        var text = Assert.Single(FindVisualChildren<TextBlock>(notice), t => t.IsVisible && t.Text == message);
        var dpi = VisualTreeHelper.GetDpi(nav);
        var typeface = new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch);
        var required = new FormattedText(message, text.Language.GetEquivalentCulture(), text.FlowDirection,
            typeface, text.FontSize, text.Foreground, null, TextOptions.GetTextFormattingMode(text), dpi.PixelsPerDip)
            .WidthIncludingTrailingWhitespace;
        var available = Rect.Intersect(Bounds(text), Bounds(notice)).Width - text.Padding.Left - text.Padding.Right;
        Assert.True(available + 1 / dpi.DpiScaleX >= required,
            $"{activePage} at {nav.ActualWidth} DIP: notification needs {required:0.##} DIP, has {available:0.##}");

        // Compare the rendered labels rather than the button slots to catch selection-dependent padding changes.
        return tabs.Select(tab =>
        {
            var label = Assert.Single(FindVisualChildren<TextBlock>(tab), t => t.IsVisible && Equals(t.Text, tab.Content));
            var rect = Bounds(label);
            return new Point(Math.Round(rect.Left * dpi.DpiScaleX), Math.Round(rect.Top * dpi.DpiScaleY));
        }).ToArray();
    }

    private static void SavePreview(FrameworkElement element, string name)
    {
        var directory = Environment.GetEnvironmentVariable("KANBAN_UI_PREVIEW_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        WritePreview(directory, name, RenderPreview(element));
    }

    private static RenderTargetBitmap RenderPreview(FrameworkElement element)
    {
        // Callers wait for their actual ready state (including animated details).
        // A fixed delay can capture an empty shell while still letting tests pass.
        DoEvents();
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(
            (int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }

    private static void WritePreview(string directory, string name, BitmapSource bitmap)
    {
        Directory.CreateDirectory(directory);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(directory, _previewPrefix + name + ".png"));
        encoder.Save(output);
    }

    private static void VerifySchemePicker(MainWindow window, MainWindowViewModel vm)
    {
        vm.ChangeFilterCommand.Execute("Settings");
        DoEvents();
        var settings = FindVisualChild<SettingsView>(window)!;
        var picker = (ListBox)settings.FindName("SchemePicker");
        var service = vm.Settings.Theme;
        Assert.Equal(6, picker.Items.Count);
        Assert.Equal(ColorScheme.Workflow, picker.SelectedValue);
        var action = (SolidColorBrush)window.FindResource("PrimaryButtonBrush");
        var card = (SolidColorBrush)window.FindResource("TaskDoingBackgroundBrush");
        string[] faceKeys = ["TaskTodoBackgroundBrush", "TaskDoingBackgroundBrush", "BlockedCardBackgroundBrush", "TaskDoneBackgroundBrush"];
        Color[] CardColors() => faceKeys.Select(key => ((SolidColorBrush)window.FindResource(key)).Color).ToArray();
        var frame = (Border)window.FindName("WindowFrame");
        var outline = (Border)window.FindName("WindowOutline");
        var nav = FindVisualChild<TopNavControl>(window)!;
        var titleBar = FindVisualChild<Border>(Assert.IsType<StackPanel>(nav.Content))!;
        var toolbar = Assert.IsType<Border>(FindVisualChild<BoardFilterBar>(nav)!.Content);
        Assert.False(outline.IsHitTestVisible);
        Assert.Equal(new Thickness(1), outline.BorderThickness);
        Assert.Equal(frame.CornerRadius, outline.CornerRadius);
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            service.SetTheme(theme, persist: false);
            var workflow = CardColors();
            var variants = new HashSet<(Color, Color)>();
            foreach (var scheme in service.Schemes.Reverse())
            {
                picker.SetCurrentValue(Selector.SelectedValueProperty, scheme.Id);
                DoEvents();
                Assert.Equal(scheme.Id, service.CurrentScheme);
                Assert.Equal(theme, service.CurrentTheme);
                Assert.Same(window.FindResource("AppBackgroundBrush"), frame.Background);
                Assert.Same(window.FindResource("WindowOutlineBrush"), outline.BorderBrush);
                Assert.Same(window.FindResource("TopNavBackgroundBrush"), titleBar.Background);
                Assert.Same(window.FindResource("ToolbarBackgroundBrush"), toolbar.Background);
                Assert.Same(card, window.FindResource("TaskDoingBackgroundBrush"));
                Assert.Equal(workflow, CardColors());
                Assert.True(variants.Add((((SolidColorBrush)titleBar.Background).Color, action.Color)));
                var item = (ListBoxItem)picker.ItemContainerGenerator.ContainerFromItem(scheme);
                Assert.True(item.IsSelected);
                var sample = Assert.IsType<Border>(item.Template.FindName("SampleWindow", item));
                Assert.Same(theme == AppTheme.Dark ? scheme.Dark : scheme.Light, sample.DataContext);
                Assert.Equal(((SolidColorBrush)frame.Background).Color, ((SolidColorBrush)sample.Background).Color);
            }
        }
        service.SetTheme(AppTheme.Light);
        vm.ChangeFilterCommand.Execute("Today");
        DoEvents();
        Assert.Equal("Board", vm.ActivePage);
        Assert.False(vm.Board.IncludeNotes);
        var boardTab = FindButtons(nav).First(b => Equals(b.CommandParameter, "Board"));
        Assert.Same(window.FindResource("TopNavActiveBrush"), boardTab.Foreground);
        Assert.Same(window.FindResource("TopNavTextBrush"), FindButtons(nav).Single(b => Equals(b.CommandParameter, "Calendar")).Foreground);
        vm.ChangeFilterCommand.Execute("WithAttachments");
        Assert.False(vm.Board.IncludeNotes);
        VerifyNotesWall(window, vm);
        vm.ChangeFilterCommand.Execute("Board");
        DoEvents();
        SaveWorkflowPreviews(window, vm);
    }

    private static void VerifyNotesWall(MainWindow window, MainWindowViewModel vm)
    {
        vm.ChangeFilterCommand.Execute("Notes");
        DoEvents();
        var wall = FindVisualChild<NotesView>(window)!;
        Assert.True(wall.IsVisible && vm.Board.IncludeNotes);
        Assert.False(vm.IsBoardViewVisible || vm.IsWorkspaceFilterVisible);
        Assert.Equal("Notes", vm.ActivePage);
        var tabs = FindButtons(FindVisualChild<TopNavControl>(window)!).ToList();
        var boardIndex = tabs.FindIndex(b => Equals(b.CommandParameter, "Board"));
        Assert.Equal("Notes", tabs[boardIndex + 1].CommandParameter);
        Assert.Same(window.FindResource("TopNavActiveBrush"), tabs[boardIndex + 1].Foreground);
        vm.Board.Notes.Clear();
        DoEvents();
        Assert.True(((Button)wall.FindName("FirstNoteButton")).IsVisible);
        SavePreview(window, "Notes-wall-empty");
        var popup = FindVisualChild<SpotlightCardControl>(window)!;
        var detail = (Grid)popup.FindName("NoteDetailContent");
        var shell = (Border)popup.FindName("NoteShell");
        ((Button)wall.FindName("FirstNoteButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WaitUntil(() => vm.Board.IsNoteSpotlightEditing && detail.IsVisible && detail.Opacity >= 0.999);
        Assert.Same(window.FindResource("NoteCardBackgroundBrush"), shell.Background);
        var picker = (ListBox)popup.FindName("PaperPicker");
        Assert.True(picker.IsVisible);
        Assert.Equal(10, picker.Items.Count);
        foreach (var color in Enum.GetValues<NoteColor>())
        {
            picker.SetCurrentValue(Selector.SelectedValueProperty, color);
            DoEvents();
            Assert.Equal(color, vm.Board.NoteColorDraft);
            Assert.Equal(NoteColor.Butter, vm.Board.FocusedNote!.PaperColor);
            Assert.Same(window.FindResource(Converters.NoteColorBrushConverter.Key(color, null)), shell.Background);
        }
        picker.SetCurrentValue(Selector.SelectedValueProperty, NoteColor.Sky);
        ((TextBox)popup.FindName("NoteTitleEditor")).SetCurrentValue(TextBox.TextProperty, "试验便签");
        vm.Board.NoteContentDraft = "独立内容检索";
        vm.Board.NoteTagsDraft = "设备";
        SavePreview(window, "Note-colors-editor");
        vm.Board.SaveNoteCommand.Execute(null);
        WaitUntil(() => vm.Board.IsNoteSpotlightPreviewing);
        Assert.Equal("试验便签", vm.Board.FocusedNote!.Title);
        Assert.Equal(NoteColor.Sky, vm.Board.FocusedNote.PaperColor);
        var close = FindButtons(detail).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "收起备忘录");
        close.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WaitUntil(() => !vm.Board.IsSpotlightOpen);
        vm.Board.NoteSearchText = "独立内容检索";
        DoEvents();
        var firstCard = Assert.Single(FindVisualChildren<NoteCardControl>(wall));
        Assert.True(firstCard.IsSticker);
        var colors = firstCard.ContextMenu!;
        colors.PlacementTarget = firstCard;
        colors.Placement = PlacementMode.Bottom;
        colors.IsOpen = true;
        WaitUntil(() => colors.IsVisible && colors.Items.Count == 10);
        DoEvents();
        colors.UpdateLayout();
        SavePreview(colors, "Notes-color-menu");
        Assert.True(IsVisibleText(colors, "晴空蓝"), string.Join(",", FindVisualChildren<TextBlock>(colors).Select(t => t.Text)));
        Assert.Equal("晴空蓝", colors.Items.Cast<MenuItem>().Single(item => item.IsChecked).Header);
        colors.Items.Cast<MenuItem>().Single(item => Equals(item.Header, "薄荷绿"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        colors.IsOpen = false;
        WaitUntil(() => FindVisualChild<StickerPaper>(firstCard)?.PaperColor == NoteColor.Mint);
        firstCard.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent
        });
        WaitUntil(() => vm.Board.IsNoteSpotlightPreviewing && detail.Opacity >= 0.999 && detail.IsVisible);
        Assert.True(IsVisibleText(detail, "试验便签"));
        Assert.Same(window.FindResource("PaperMintBrush"), shell.Background);
        close.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WaitUntil(() => !vm.Board.IsSpotlightOpen);
        vm.Board.NoteSearchText = "不存在的便签";
        DoEvents();
        Assert.True(IsVisibleText(wall, "没有匹配的备忘录"));
        vm.Board.NoteSearchText = string.Empty;
        vm.Board.Notes.Clear();
        var items = new (string Title, string Content, string Tag)[]
        {
            ("周一会签", "带上泵房剖面、会签单。\n重点核对管架标高和检修通道。", "设计评审"),
            ("常用图幅换算", "A0 = 2 张 A1\nA2 = 0.5 张 A1\nA3 = 0.25 张 A1", "速查"),
            ("出图前再看一眼", "- 图号和版次\n- 北向、比例和图签\n- 设备表位号", "出图"),
            ("管口方位", "等设备专业返回厂家终版图，再定弯头方向。", "设备"),
            ("现场记录", "东侧平台净空偏小，周三带卷尺复核。", "现场"),
            ("支架材料表", "按最新支架编号排序。\n注意区分固定和导向。", "管道"),
            ("下次一起讨论", "标注样式统一后，旧版图纸是否需要同步？", "设计评审"),
            ("资料位置", "项目共享目录 → 工艺 → 最新流程图", "速查"),
            ("校审回复", "每一条意见都写清修改位置，附上更新后的图号。", "出图"),
            ("设备接口表", "P-102 A/B 的接口尺寸有变更，记得同步给配管。", "设备")
        };
        for (var i = 0; i < items.Length; i++)
        {
            var (title, content, tag) = items[i];
            var paperColor = new[] { NoteColor.Butter, NoteColor.Sky, NoteColor.Apricot, NoteColor.Mint, NoteColor.Rose,
                NoteColor.Lilac, NoteColor.Sage, NoteColor.Mist, NoteColor.Coral, NoteColor.Lagoon }[i];
            var note = new NoteItem { Id = new Guid(i * 983 + 3, 1, 2, new byte[8]), Title = title, Content = content, PaperColor = paperColor };
            note.Tags.Add(tag);
            if (i % 3 == 0) note.Attachments.Add(new AttachmentItem { OriginalFileName = title + ".dwg" });
            vm.Board.Notes.Add(note);
        }
        App.Services.GetRequiredService<NotificationService>().Notify(string.Empty);
        foreach (var width in new[] { 1100, 1512 })
        {
            window.Width = width;
            window.Height = width == 1100 ? 720 : 900;
            DoEvents();
            window.UpdateLayout();
            var stickers = FindVisualChildren<NoteCardControl>(wall).ToArray();
            Assert.Equal(items.Length, stickers.Length);
            Assert.All(stickers, card => Assert.True(card.IsVisible && card.IsSticker && card.ActualWidth > 200));
            Assert.Equal(width == 1100 ? 4 : 5, FindVisualChild<UniformGrid>(wall)!.Columns);
            Assert.False(((Button)wall.FindName("FirstNoteButton")).IsVisible);
            SavePreview(window, $"Notes-wall-{width}");
        }
        vm.Settings.Theme.SetTheme(AppTheme.Dark, persist: false);
        SavePreview(window, "Notes-wall-dark");
        vm.Settings.Theme.SetTheme(AppTheme.Light, persist: false);
        var focusCard = FindVisualChildren<NoteCardControl>(wall).First();
        Assert.True(focusCard.Focus());
        var paper = FindVisualChild<StickerPaper>(focusCard)!;
        WaitUntil(() => paper.Raised && ((TranslateTransform)focusCard.FindName("PaperLift")).Y < -4.9
            && ((RotateTransform)focusCard.FindName("PaperAngle")).Angle == 0
            && ((double)paper.GetValue(StickerPaper.LiftProperty)) >= .999);
        SavePreview(window, "Notes-wall-lift");
        vm.Board.OpenNoteCommand.Execute(vm.Board.Notes[2]);
        WaitUntil(() => detail.IsVisible && detail.Opacity >= 0.999);
        SavePreview(window, "Notes-wall-open");
        vm.Board.CloseSpotlightCommand.Execute(null);
        vm.Board.Refresh();
    }

    private static void SaveWorkflowPreviews(MainWindow window, MainWindowViewModel vm)
    {
        var directory = Environment.GetEnvironmentVariable("KANBAN_UI_PREVIEW_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        var board = vm.Board;
        var service = vm.Settings.Theme;
        // Sample only the bound collections. No example records are written to a database.
        var lanes = new[] { board.TodoTasks, board.DoingTasks, board.BlockedTasks, board.DoneTasks };
        foreach (var lane in lanes) lane.Clear();
        board.Notes.Clear();
        void Card(int index, string title, string detail, string tag, int due, bool high = false)
        {
            var task = new TaskItem
            {
                Title = title, Description = detail, Status = (KanbanForOne.Models.TaskStatus)index,
                StartDate = DateTime.Today.AddDays(due - 2), EndDate = DateTime.Today.AddDays(due),
                Priority = high ? TaskPriority.High : TaskPriority.Medium
            };
            task.Tags.Add("P-2026-018");
            task.Tags.Add(tag);
            if (high) task.Attachments.Add(new AttachmentItem { OriginalFileName = title + ".dwg" });
            lanes[index].Add(task);
        }
        try
        {
            Card(0, "核对泵房设备布置图", "复核检修通道宽度，标出需要调整的管线。", "设备", 0, true);
            Card(0, "补充支架材料清单", "按最新支架编号复核数量，区分固定支架和导向支架。", "管道", 3);
            Card(0, "整理校核意见回复", "逐项标注已修改的图号和版次。", "工艺", 4);
            Card(1, "校核 A 区管道平面图", "核对管底标高和设备检修净距，更新两处支架编号。", "管道", 0, true);
            Card(1, "更新工艺流程图", "按设备表统一泵位号，并同步修改图例。", "工艺", 2);
            Card(2, "确认泵出口管口方位", "等设备专业返回厂家终版图，再定弯头方向。", "设备", -2, true);
            Card(2, "复核预留洞口尺寸", "等结构专业反馈梁底标高。", "结构", 2);
            Card(3, "提交管架基础布置条件", "图纸两张。", "管道", -2);
            Card(3, "核对换热器接口表", "流程图位号已对齐。", "设备", -1);
            Card(3, "归档上版管道轴测图", "包含材料表。", "管道", -1);
            App.Services.GetRequiredService<NotificationService>().Notify(string.Empty);
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                service.SetTheme(theme, persist: false);
                foreach (var option in service.Schemes)
                {
                    service.SetScheme(option.Id, persist: false);
                    var bitmap = RenderPreview(window);
                    var suffix = theme == AppTheme.Dark ? "-Dark" : "";
                    WritePreview(directory, $"Board-{option.Id}{suffix}", bitmap);

                    // Sample the empty left inset to catch an opaque child covering the intended fill.
                    foreach (var (y, key) in new[] { (25, "TopNavBackgroundBrush"), (85, "ToolbarBackgroundBrush"),
                                 (bitmap.PixelHeight - 30, "MainContentBackgroundBrush") })
                    {
                        var pixel = new byte[4];
                        bitmap.CopyPixels(new Int32Rect(8, y, 1, 1), pixel, 4, 0);
                        var actual = Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
                        Assert.Equal(((SolidColorBrush)window.FindResource(key)).Color, actual);
                    }

                    if (option.Id != ColorScheme.Workflow || theme != AppTheme.Light) continue;
                    // Use the captured frame so the preview never holds a live brush on the window.
                    var desktop = new Border
                    {
                        Background = Brushes.White, Padding = new Thickness(32),
                        Child = new Image { Source = bitmap, Stretch = Stretch.None }
                    };
                    desktop.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    desktop.Arrange(new Rect(desktop.DesiredSize));
                    SavePreview(desktop, "Board-on-white");
                }
            }
        }
        finally
        {
            service.SetScheme(ColorScheme.Workflow, persist: false);
            service.SetTheme(AppTheme.Light, persist: false);
            board.Refresh();
        }
    }

    private static void VerifyThemeSwitching(MainWindow window, MainWindowViewModel vm, CalendarView calendar)
    {
        var theme = App.Services.GetRequiredService<ThemeService>();
        var light = new ResourceDictionary { Source = new Uri("/KanbanForOne;component/Styles/LightPalette.xaml", UriKind.RelativeOrAbsolute) };
        var dark = new ResourceDictionary { Source = new Uri("/KanbanForOne;component/Styles/DarkPalette.xaml", UriKind.RelativeOrAbsolute) };
        Assert.Equal(light.Count, dark.Count);
        var originals = light.Keys.Cast<object>().Where(key => light[key] is SolidColorBrush)
            .ToDictionary(key => key, key => (SolidColorBrush)Application.Current.FindResource(key));
        var existingStatusBrush = new KanbanForOne.Converters.TaskStatusBackgroundConverter().Convert(
            KanbanForOne.Models.TaskStatus.Doing, typeof(Brush), null!, System.Globalization.CultureInfo.InvariantCulture);

        theme.SetTheme(AppTheme.Dark, persist: false);
        DoEvents();
        foreach (var (key, brush) in originals)
        {
            Assert.True(dark.Contains(key), $"Dark theme is missing {key}");
            Assert.Same(brush, Application.Current.FindResource(key));
            Assert.Equal(((SolidColorBrush)dark[key]).Color, brush.Color);
        }
        Assert.Same(existingStatusBrush, new KanbanForOne.Converters.TaskStatusBackgroundConverter().Convert(
            KanbanForOne.Models.TaskStatus.Doing, typeof(Brush), null!, System.Globalization.CultureInfo.InvariantCulture));
        var background = (SolidColorBrush)((Border)window.FindName("WindowFrame")).Background;
        Assert.True(background.Color.R < 80 && background.Color.G < 80 && background.Color.B < 80);
        Assert.True(vm.Settings.Theme.IsDarkTheme);
        CardHoverAssertions.Verify();
        _previewPrefix = "Dark-";
        foreach (var page in new[] { "Board", "Calendar", "WorkHourSummary", "DesignConditions", "ReviewOpinions", "Archived", "Backup", "Settings", "About" })
        {
            vm.ChangeFilterCommand.Execute(page);
            DoEvents();
            window.UpdateLayout();
            SavePreview(window, page);
        }
        VerifyReceivedArchiveTheme(window, vm, AppTheme.Dark);
        VerifyEditors(window, vm);
        SaveCardPalettePreview();
        SaveModuleCardPreview(calendar);
        _previewPrefix = string.Empty;

        theme.SetTheme(AppTheme.Light, persist: false);
        DoEvents();
        foreach (var (key, brush) in originals)
        {
            Assert.Same(brush, Application.Current.FindResource(key));
            Assert.Equal(((SolidColorBrush)light[key]).Color, brush.Color);
        }
        Assert.True(vm.Settings.Theme.IsLightTheme);
        VerifyReceivedArchiveTheme(window, vm, AppTheme.Light);
    }

    private static void VerifyReceivedArchiveTheme(MainWindow window, MainWindowViewModel vm, AppTheme expectedTheme)
    {
        vm.ChangeFilterCommand.Execute("DesignConditions");
        vm.DesignConditions.SelectedArchiveKind = DesignConditionArchiveKind.Received;
        DoEvents();
        var view = FindVisualChild<DesignConditionView>(window)!;
        Assert.Equal("UI200", vm.DesignConditions.SelectedProject);
        Assert.Equal("UI200", FindVisualChild<ComboBox>(view)!.SelectedItem);
        Assert.True(IsVisibleText(view, "接受设计条件存档"));
        Assert.True(IsVisibleText(view, "新增接受条件"));
        Assert.Equal("条件提出人", ((DataGridTemplateColumn)view.FindName("ReceiverColumn")).Header);
        var acceptedColor = ((SolidColorBrush)view.FindResource("DesignConditionModuleAccentBrush")).Color;
        var issuedColor = ((SolidColorBrush)Application.Current.FindResource("DesignConditionModuleAccentBrush")).Color;
        Assert.NotEqual(issuedColor, acceptedColor);
        Assert.Equal(expectedTheme, App.Services.GetRequiredService<ThemeService>().CurrentTheme);
        if (expectedTheme == AppTheme.Dark)
        {
            var theme = App.Services.GetRequiredService<ThemeService>();
            theme.SetTheme(AppTheme.Light, persist: false);
            DoEvents();
            Assert.NotEqual(acceptedColor, ((SolidColorBrush)view.FindResource("DesignConditionModuleAccentBrush")).Color);
            Assert.Equal(
                ((SolidColorBrush)Application.Current.FindResource("ReceivedDesignConditionModuleAccentBrush")).Color,
                ((SolidColorBrush)view.FindResource("DesignConditionModuleAccentBrush")).Color);
            theme.SetTheme(AppTheme.Dark, persist: false);
            DoEvents();
            Assert.Equal(acceptedColor, ((SolidColorBrush)view.FindResource("DesignConditionModuleAccentBrush")).Color);
        }
        foreach (var width in new[] { 1100d, 1512d })
        {
            window.Width = width;
            window.Height = width == 1100 ? 720 : 900;
            DoEvents();
            Assert.Equal("UI200", vm.DesignConditions.SelectedProject);
            Assert.Equal("UI200", FindVisualChild<ComboBox>(view)!.SelectedItem);
            var projectFilter = FindVisualChild<ComboBox>(view)!;
            Assert.Equal("UI200", ((ContentPresenter)projectFilter.Template.FindName("ContentSite", projectFilter)).Content);
            Assert.True(IsVisibleText(FindVisualChild<ComboBox>(view)!, "UI200"), "保留的项目筛选必须显示在下拉框中");
            SavePreview(window, $"Received-conditions-{width:0}");
        }
        vm.DesignConditions.SetViewCommand.Execute("Summary");
        DoEvents();
        Assert.True(IsVisibleText(view, vm.DesignConditions.SummaryDescription));
        SavePreview(window, "Received-condition-summary");
        vm.DesignConditions.SetViewCommand.Execute("List");
        vm.DesignConditions.SelectedArchiveKind = DesignConditionArchiveKind.Issued;
        window.Width = 1512;
        window.Height = 900;
        DoEvents();
        Assert.Equal(issuedColor, ((SolidColorBrush)view.FindResource("DesignConditionModuleAccentBrush")).Color);
        Assert.Equal("接收人", ((DataGridTemplateColumn)view.FindName("ReceiverColumn")).Header);
    }

    private static void SaveCardPalettePreview()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("KANBAN_UI_PREVIEW_DIR"))) return;

        // These samples only belong to this detached visual tree; no workspace or repository is changed.
        Brush BrushResource(string key) => (Brush)Application.Current.FindResource(key);
        TextBlock Label(string text, double size, bool strong = false) => new()
        {
            Text = text,
            FontSize = size,
            FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = BrushResource(strong ? "TextPrimaryBrush" : "TextSecondaryBrush")
        };

        var content = new StackPanel();
        content.Children.Add(Label("卡片配色 · 实际控件预览", 22, strong: true));
        var subtitle = Label("五类卡片并列展示，底部为归档紧凑卡片", 12);
        subtitle.Margin = new Thickness(0, 8, 0, 24);
        content.Children.Add(subtitle);

        var columns = new Grid();
        content.Children.Add(columns);
        var headings = new[] { "待办", "进行中", "卡住", "完成", "备忘录" };
        var titles = new[,]
        {
            { "整理本周工作清单", "补充设备接口资料", "项目资料整理" },
            { "更新管道布置图", "校核设备基础条件", "方案深化记录" },
            { "等待供应商确认尺寸", "待补充上游设计条件", "接口协调记录" },
            { "发布本周设计成果", "完成设备清单复核", "阶段成果交付" },
            { "周会要点", "现场核对提醒", "会议记录备忘" }
        };
        var descriptions = new[,]
        {
            { "梳理交付顺序，确认本周需要协调的事项。", "核对接口清单，准备下一轮专业协同。" },
            { "根据最新设备资料，完善检修与操作空间。", "核对基础标高与定位尺寸，整理校核意见。" },
            { "已发送尺寸确认单，收到回复后继续布置。", "暂缺工艺参数，待专业确认后补充设计。" },
            { "图纸与清单已整理完成，并提交项目归档。", "数量与规格已核对，相关修改同步完成。" },
            { "下次会议确认接口边界，提前汇总待办问题。", "带上最新图纸，重点记录检修通道与净空。" }
        };

        for (var index = 0; index < headings.Length; index++)
        {
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            var cards = new StackPanel();
            var heading = Label(headings[index], 16, strong: true);
            heading.Margin = new Thickness(0, 0, 0, 18);
            cards.Children.Add(heading);

            for (var row = 0; row < 3; row++)
            {
                var compact = row == 2;
                if (compact)
                {
                    var archiveLabel = Label("归档 · 紧凑显示", 11);
                    archiveLabel.Margin = new Thickness(0, 10, 0, 12);
                    cards.Children.Add(archiveLabel);
                }

                FrameworkElement card;
                if (index == 4)
                {
                    card = new NoteCardControl
                    {
                        IsCompact = compact,
                        DataContext = new NoteItem
                        {
                            Title = titles[index, row],
                            Content = compact ? string.Empty : descriptions[index, row],
                            TagsDisplay = "工作记录",
                            IsArchived = compact,
                            UpdatedAt = DateTime.Today
                        }
                    };
                }
                else
                {
                    card = new TaskCardControl
                    {
                        IsCompact = compact,
                        DataContext = new TaskItem
                        {
                            Title = titles[index, row],
                            Description = compact ? string.Empty : descriptions[index, row],
                            Status = (KanbanForOne.Models.TaskStatus)index,
                            Priority = TaskPriority.Medium,
                            StartDate = DateTime.Today,
                            EndDate = DateTime.Today.AddDays(3),
                            TagsDisplay = "项目协同",
                            IsArchived = compact
                        }
                    };
                }
                // Keep the sample rows aligned while allowing each real card to size naturally.
                card.VerticalAlignment = VerticalAlignment.Top;
                cards.Children.Add(new Border { Height = compact ? 110 : 204, Child = card });
            }

            var column = new Border
            {
                Background = BrushResource("ColumnBackgroundBrush"),
                BorderBrush = BrushResource("BorderBrushSoft"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 14, 10, 12),
                Margin = new Thickness(0, 0, index == headings.Length - 1 ? 0 : 12, 0),
                Child = cards
            };
            Grid.SetColumn(column, index);
            columns.Children.Add(column);
        }

        var preview = new Border
        {
            Width = 1512,
            Background = BrushResource("MainContentBackgroundBrush"),
            Padding = new Thickness(24),
            UseLayoutRounding = true,
            Child = content
        };
        System.Windows.Documents.TextElement.SetFontFamily(preview, (FontFamily)Application.Current.FindResource("AppFontFamily"));
        TextOptions.SetTextFormattingMode(preview, TextFormattingMode.Display);
        preview.Measure(new Size(preview.Width, double.PositiveInfinity));
        preview.Arrange(new Rect(new Point(), preview.DesiredSize));
        SavePreview(preview, "Card-palette");
    }

    private static void SaveModuleCardPreview(CalendarView calendar)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("KANBAN_UI_PREVIEW_DIR"))) return;

        // Render the actual calendar templates with in-memory examples only.
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        void AddColumn(int column, string heading, string templateKey, object[] samples)
        {
            var content = new StackPanel { Margin = new Thickness(column == 0 ? 0 : 16, 0, 0, 0) };
            content.Children.Add(new TextBlock
            {
                Text = heading, FontSize = 16, FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)Application.Current.FindResource("TextPrimaryBrush"),
                Margin = new Thickness(0, 0, 0, 16)
            });
            foreach (var sample in samples)
            {
                var card = (FrameworkElement)((DataTemplate)calendar.Resources[templateKey]).LoadContent();
                card.DataContext = sample;
                content.Children.Add(card);
            }
            Grid.SetColumn(content, column);
            grid.Children.Add(content);
        }

        AddColumn(0, "人工时 · 赭金边框", "CalendarWorkHourListTemplate",
        [
            new WorkHourEntry { ProjectNumber = "P2026-01", Discipline = "设备", WorkActivity = "图纸校核", HourUnits = 350, Remark = "复核设备基础尺寸与接口条件。" },
            new WorkHourEntry { ProjectNumber = "P2026-02", Discipline = "管道", WorkActivity = "专业协调", HourUnits = 200, Remark = "汇总本轮接口调整意见。" }
        ]);
        AddColumn(1, "设计条件归档 · 青绿边框", "CalendarDesignConditionListTemplate",
        [
            new DesignConditionEntry { ProjectNumber = "P2026-01", ConditionName = "设备基础条件", IssuingDiscipline = "设备", ReceivingDiscipline = "土建", DrawingSize = "A1", DrawingCount = 3 },
            new DesignConditionEntry { ProjectNumber = "P2026-02", ConditionName = "管道接口条件", IssuingDiscipline = "管道", ReceivingDiscipline = "设备", DrawingSize = "A2", DrawingCount = 2 }
        ]);

        var preview = new UserControl
        {
            Width = 960,
            DataContext = calendar.DataContext,
            FontFamily = (FontFamily)Application.Current.FindResource("AppFontFamily"),
            Content = new Border
            {
                Background = (Brush)Application.Current.FindResource("MainContentBackgroundBrush"),
                Padding = new Thickness(24), Child = grid
            },
            UseLayoutRounding = true
        };
        preview.Measure(new Size(preview.Width, double.PositiveInfinity));
        preview.Arrange(new Rect(new Point(), preview.DesiredSize));
        SavePreview(preview, "Module-cards");
    }

    private static void VerifyEditors(MainWindow window, MainWindowViewModel vm)
    {
        window.Width = 1512;
        window.Height = 900;
        vm.ChangeFilterCommand.Execute("Board");
        DoEvents();
        vm.Board.CloseSpotlightCommand.Execute(null);
        DoEvents();
        var task = new TaskItem
        {
            Title = "确认设计方案与接口约定",
            Description = "## 评审要点\n核对 **设备接口**，记录变更原因。\n- 确认管口与支架位置\n- 补充校核说明\n接口编号：`P-102`\n[项目资料](https://example.com/project)",
            Status = KanbanForOne.Models.TaskStatus.Doing,
            Priority = TaskPriority.High,
            StartDate = DateTime.Today,
            EndDate = DateTime.Today.AddDays(3)
        };
        task.Tags.Add("设计评审");
        task.Tags.Add("接口确认");
        task.Attachments.Add(new AttachmentItem
        {
            OriginalFileName = "接口核对清单.pdf", FileExtension = ".pdf", FileSizeBytes = 24680,
            OwnerId = task.Id, OwnerType = AttachmentOwnerType.Task
        });
        vm.Board.OpenTaskCommand.Execute(task);
        WaitForSpotlightContent(window, vm.Board, "TaskDetailContent", task.Title,
            "评审要点", "设计评审", "接口核对清单.pdf");
        SavePreview(window, "Task-details");
        var popup = FindVisualChild<SpotlightCardControl>(window)!;
        var taskShell = (Border)popup.FindName("TaskShell");
        var paperEdge = (Border)popup.FindName("TaskPaperEdge");
        Assert.False(paperEdge.IsHitTestVisible);
        var label = (TextBlock)popup.FindName("TaskStatusLabel");
        Assert.Same(window.FindResource("TaskDoingBackgroundBrush"), taskShell.Background);
        vm.Board.EditSpotlightCommand.Execute(null);
        window.Width = 1100;
        window.Height = 720;
        foreach (var (status, brush, title) in new[]
        {
            (KanbanForOne.Models.TaskStatus.Todo, "TaskTodo", "待办"),
            (KanbanForOne.Models.TaskStatus.Done, "TaskDone", "完成"),
            (KanbanForOne.Models.TaskStatus.Blocked, "BlockedCard", "卡住")
        })
        {
            vm.Board.TaskStatusDraft = status;
            DoEvents();
            Assert.Equal(title, label.Text);
            Assert.Same(window.FindResource(brush + "BackgroundBrush"), taskShell.Background);
            Assert.Same(window.FindResource($"Task{status}BorderBrush"), paperEdge.Background);
            Assert.Same(window.FindResource(brush + "AccentBrush"), label.Foreground);
            Assert.Equal(KanbanForOne.Models.TaskStatus.Doing, task.Status);
        }
        Assert.True(BindingOperations.IsDataBound(taskShell, Canvas.LeftProperty));
        Assert.True(BindingOperations.IsDataBound(taskShell, FrameworkElement.HeightProperty));
        Assert.Equal(vm.Board.SpotlightLeft, Canvas.GetLeft(taskShell), precision: 1);
        Assert.True(((TextBox)popup.FindName("TaskBodyEditor")).ActualHeight >= 85);
        SavePreview(window, "Task-blocked-edit");
        vm.Board.CancelSpotlightEditCommand.Execute(null);
        DoEvents();
        Assert.Same(window.FindResource("TaskDoingBackgroundBrush"), taskShell.Background);
        Assert.Same(window.FindResource("TaskDoingBorderBrush"), paperEdge.Background);
        window.Width = 1512;
        window.Height = 900;
        vm.Board.CloseSpotlightCommand.Execute(null);
        DoEvents();
        var note = new NoteItem
        {
            Title = "本周评审备忘",
            Content = "## 会议记录\n本周优先完成 **接口确认**。\n- 汇总各专业反馈\n- 周五前完成复核\n约定编号：`REVIEW-01`"
        };
        note.Tags.Add("项目备忘");
        note.Attachments.Add(new AttachmentItem
        {
            OriginalFileName = "评审记录.txt", FileExtension = ".txt", FileSizeBytes = 1024,
            OwnerId = note.Id, OwnerType = AttachmentOwnerType.Note
        });
        vm.Board.OpenNoteCommand.Execute(note);
        WaitForSpotlightContent(window, vm.Board, "NoteDetailContent", note.Title,
            "会议记录", "项目备忘", "评审记录.txt");
        SavePreview(window, "Note-details");
        vm.Board.CloseSpotlightCommand.Execute(null);
        DoEvents();

        var editorVm = new KanbanForOne.Modules.DesignConditions.ViewModels.DesignConditionEditorViewModel(
            null, DateTime.Today, new[] { "工艺", "设备" }, new[] { "测试人员" });
        var condition = (DesignConditionEditorDialog)Activator.CreateInstance(
            typeof(DesignConditionEditorDialog), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null, new object[] { editorVm, App.Services.GetRequiredService<DesignConditionAttachmentStorageService>() }, null)!;
        condition.Owner = window;
        condition.Show();
        DoEvents();
        VerifyDialogSurface(condition, "ConditionDialogSurfaceBrush");
        Assert.True(IsVisibleText(condition, editorVm.EditorTitle));
        Assert.True(IsVisibleText(condition, "接收人 *"));
        var combo = FindVisualChild<ComboBox>(condition)!;
        combo.IsDropDownOpen = true;
        DoEvents();
        Assert.True(((Popup)combo.Template.FindName("PART_Popup", combo)).IsOpen);
        combo.SelectedIndex = 0;
        combo.IsDropDownOpen = false;
        Assert.Equal("工艺", editorVm.IssuingDiscipline);
        SavePreview(condition, "Design-condition-editor");
        condition.Close();

        var receivedEditorVm = new KanbanForOne.Modules.DesignConditions.ViewModels.DesignConditionEditorViewModel(
            null, DateTime.Today, new[] { "工艺", "设备" }, new[] { "测试人员" }, DesignConditionArchiveKind.Received);
        var receivedDialog = (DesignConditionEditorDialog)Activator.CreateInstance(
            typeof(DesignConditionEditorDialog), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null, new object[] { receivedEditorVm, App.Services.GetRequiredService<DesignConditionAttachmentStorageService>() }, null)!;
        receivedDialog.Owner = window;
        receivedDialog.Show();
        DoEvents();
        VerifyDialogSurface(receivedDialog, "ReceivedConditionDialogSurfaceBrush");
        Assert.True(IsVisibleText(receivedDialog, receivedEditorVm.EditorTitle));
        Assert.True(IsVisibleText(receivedDialog, "条件提出人 *"));
        Assert.True(IsVisibleText(receivedDialog, "提出日期 *"));
        Assert.True(IsVisibleText(receivedDialog, "接受日期 *"));
        Assert.NotEqual(
            ((SolidColorBrush)Application.Current.FindResource("DesignConditionModuleAccentBrush")).Color,
            ((SolidColorBrush)receivedDialog.FindResource("DesignConditionModuleAccentBrush")).Color);
        SavePreview(receivedDialog, "Received-condition-editor");
        FindButtons(receivedDialog).Single(button => Equals(button.Content, "保存"))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        DoEvents();
        Assert.True(IsVisibleText(receivedDialog, "请输入项目。"));
        var error = FindVisualChildren<TextBlock>(receivedDialog).Single(item => item.Text == "请输入项目。");
        var errorBounds = error.TransformToAncestor(receivedDialog).TransformBounds(new Rect(error.RenderSize));
        Assert.True(errorBounds.Top > 0 && errorBounds.Bottom < receivedDialog.ActualHeight,
            "编辑器保存错误必须显示在当前窗口内");
        Assert.False(FindVisualChildren<ScrollViewer>(receivedDialog).Any(scroll => scroll.IsAncestorOf(error)),
            "编辑器保存错误应位于固定底栏，不应藏在滚动区中");
        SavePreview(receivedDialog, "Received-condition-validation");
        receivedDialog.Close();

        var hours = new WorkHourEntryDialog(null, DateTime.Today, ["工艺", "设备"], ["设计", "校核"]);
        hours.Owner = window;
        hours.Show();
        DoEvents();
        VerifyDialogSurface(hours, "WorkHourDialogSurfaceBrush");
        var date = (DatePicker)hours.FindName("WorkDatePicker");
        date.IsDropDownOpen = true;
        DoEvents();
        Assert.True(date.IsDropDownOpen);
        var datePopup = (Popup)date.Template.FindName("PART_Popup", date);
        var popupCalendar = datePopup.Child as System.Windows.Controls.Calendar
            ?? FindVisualChild<System.Windows.Controls.Calendar>(datePopup.Child)!;
        Assert.NotNull(popupCalendar);
        CalendarFocusAssertions.Verify(popupCalendar, DoEvents,
            state => SavePreview(popupCalendar, $"Date-picker-{state}-focus"));
        Assert.Equal(((SolidColorBrush)Application.Current.FindResource("SurfaceBrush")).Color,
            ((SolidColorBrush)popupCalendar.Background).Color);
        SavePreview(popupCalendar, "Date-picker-month");
        var calendarItem = FindVisualChild<CalendarItem>(popupCalendar)!;
        var monthGrid = (Grid)calendarItem.Template.FindName("PART_MonthView", calendarItem);
        Assert.Equal(7, monthGrid.Children.OfType<FrameworkElement>().Count(element =>
            Grid.GetRow(element) == 0 && !string.IsNullOrWhiteSpace(
                (element as TextBlock ?? FindVisualChild<TextBlock>(element))?.Text)));
        var monthHeader = (Button)calendarItem.Template.FindName("PART_HeaderButton", calendarItem);
        monthHeader.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        DoEvents();
        Assert.Equal(CalendarMode.Year, popupCalendar.DisplayMode);
        SavePreview(popupCalendar, "Date-picker-year");
        monthHeader.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        DoEvents();
        Assert.Equal(CalendarMode.Decade, popupCalendar.DisplayMode);
        popupCalendar.DisplayMode = CalendarMode.Month;
        popupCalendar.SelectedDate = DateTime.Today.AddDays(1);
        Assert.Equal(DateTime.Today.AddDays(1), date.SelectedDate);
        date.IsDropDownOpen = false;
        SavePreview(hours, "Work-hour-editor");
        hours.Close();
        var confirm = new ConfirmDialog("删除记录", "删除后无法撤销，请确认是否继续。", "删除", "取消") { Owner = window };
        confirm.Show();
        DoEvents();
        VerifyDialogSurface(confirm, "DialogSurfaceBrush");
        SavePreview(confirm, "Confirmation");
        confirm.Close();
    }

    private static void WaitForSpotlightContent(MainWindow window, BoardViewModel board,
        string detailName, string title, string bodyText, string tagText, string attachmentName)
    {
        var spotlight = FindVisualChild<SpotlightCardControl>(window)!;
        Assert.NotNull(spotlight);
        var detail = (FrameworkElement)spotlight.FindName(detailName);
        WaitUntil(() => board.IsSpotlightOpen && ReferenceEquals(detail.DataContext, board)
            && detail.IsVisible && detail.Opacity >= 0.999 && !detail.HasAnimatedProperties);
        window.UpdateLayout();
        Assert.True(detail.ActualWidth > 0 && detail.ActualHeight > 0);
        Assert.True(IsVisibleText(detail, title), "详情标题必须真正显示，不能只截取弹窗外壳");
        Assert.True(IsVisibleText(detail, tagText), "详情标签必须显示");
        Assert.True(IsVisibleText(detail, attachmentName), "详情附件必须显示");
        foreach (var action in new[] { "编辑", "删除" })
            Assert.True(IsVisibleText(detail, action), $"详情操作 {action} 必须显示");
        var markdown = FindVisualChild<MarkdownViewerControl>(detail)!;
        Assert.NotNull(markdown);
        var viewer = (FlowDocumentScrollViewer)markdown.FindName("Viewer");
        WaitUntil(() => viewer.Document is not null && new System.Windows.Documents.TextRange(
            viewer.Document.ContentStart, viewer.Document.ContentEnd).Text.Contains(bodyText));
        Assert.True(markdown.IsVisible && markdown.ActualHeight > 0, "Markdown 正文必须完成渲染");
    }

    private static void VerifyDialogSurface(Window dialog, string brush)
    {
        Assert.Equal(WindowStyle.None, dialog.WindowStyle);
        var chrome = (FrameworkElement)dialog.FindName("DialogChrome");
        var surface = chrome as Border ?? FindVisualChild<Border>(chrome)!;
        Assert.Same(Application.Current.FindResource(brush), surface.Background);
    }

    private static void VerifyArchivePage(MainWindowViewModel vm, BoardView boardView)
    {
        // 默认看板：归档横条不可见
        Assert.False(IsVisibleText(boardView, "归档"), "归档工具栏在默认视图应隐藏");
        Assert.False(IsVisibleText(boardView, "选择分区"), "分区选择器在默认视图应隐藏");

        // 切到归档视图：横条与选择器出现（等待分区数据加载完成）
        vm.ChangeFilterCommand.Execute("Archived");
        WaitUntil(() => IsVisibleText(boardView, vm.Board.ArchiveSectionSelectorHint));
        Assert.True(IsVisibleText(boardView, "归档"), "归档工具栏应可见");
        Assert.True(IsVisibleText(boardView, "选择分区"), "分区选择器应显示占位文本");
        Assert.True(IsVisibleText(boardView, vm.Board.ArchiveSectionSelectorHint), "分区数提示应显示");
        Assert.Equal("选择分区", vm.Board.ArchiveSectionSelectorText);

        // 归档对话框渲染（非模态展示）
        var defaultSection = vm.Board.ArchiveSections.Single(section => section.IsDefault);
        var dialog = new ArchiveSectionDialog(vm.Board.ArchiveSections, defaultSection);
        dialog.Show();
        DoEvents();
        VerifyDialogSurface(dialog, "DialogSurfaceBrush");
        Assert.True(IsVisibleText(dialog, "选择归档分区"), "归档对话框标题应渲染");
        Assert.True(IsVisibleText(dialog, "默认"), "默认分区标签应渲染");
        Assert.True(IsVisibleText(dialog, "0 项"), "计数徽章应渲染");
        SavePreview(dialog, "Archive-picker");
        dialog.Close();

        // 分区管理对话框渲染：副标题、搜索框、新建输入、默认分区无删除按钮
        var picker = new ArchiveSectionPickerDialog(vm.Board.ArchiveSections, null);
        picker.Show();
        DoEvents();
        VerifyDialogSurface(picker, "DialogSurfaceBrush");
        Assert.True(IsVisibleText(picker, "搜索、新建或删除分区"), "管理对话框副标题应渲染");
        var textBoxes = FindTextBoxes(picker);
        Assert.True(textBoxes.Count >= 2, "管理对话框应包含搜索框与新建输入框");
        var deleteButtons = FindButtons(picker).Where(button => button.IsVisible && ContainsText(button, "删除")).ToArray();
        Assert.True(deleteButtons.Length == 0, "默认分区不应显示删除按钮");
        SavePreview(picker, "Archive-manager");
        picker.Close();
    }

    private static void VerifySummaryPage(MainWindowViewModel vm, WorkHourSummaryView summaryView)
    {
        // 默认看板：汇总页不可见
        Assert.False(IsVisibleText(summaryView, "人工时汇总"), "汇总页在默认视图应隐藏");

        // 切到汇总视图：等待页面数据加载完成
        vm.ChangeFilterCommand.Execute("WorkHourSummary");
        WaitUntil(() => IsVisibleText(summaryView, "人工时汇总"));

        // 页面标题与副标题
        Assert.True(IsVisibleText(summaryView, "人工时汇总"), "页面标题应渲染");
        Assert.True(IsVisibleText(summaryView, "项目、专业与工作内容的工时构成"), "页面副标题应渲染");

        // 统计卡
        Assert.True(IsVisibleText(summaryView, "总工时"), "统计卡-总工时应渲染");
        Assert.True(IsVisibleText(summaryView, "原始记录"), "统计卡-原始记录应渲染");
        Assert.True(IsVisibleText(summaryView, "汇总组合"), "统计卡-汇总组合应渲染");

        // 查询模式切换
        Assert.True(IsVisibleText(summaryView, "按月"), "按月模式按钮应渲染");
        Assert.True(IsVisibleText(summaryView, "日期区间"), "日期区间按钮应渲染");
        Assert.True(IsVisibleText(summaryView, "本月"), "本月按钮应渲染");

        // 导出按钮
        Assert.True(IsVisibleText(summaryView, "导出 Excel"), "导出按钮应渲染");

        // 双面板与空态（干净库无数据）
        Assert.True(IsVisibleText(summaryView, "工时分布"), "工时分布面板应渲染");
        Assert.True(IsVisibleText(summaryView, "汇总明细"), "汇总明细面板应渲染");
        Assert.True(IsVisibleText(summaryView, "当前范围没有人工时"), "空态提示应渲染");
    }

    private static void VerifySummaryEditing(MainWindow window, MainWindowViewModel main, WorkHourSummaryView view)
    {
        var repository = App.Services.GetRequiredService<WorkHourRepository>();
        var vm = main.WorkHourSummary;
        var today = main.Calendar.SelectedCalendarDate;
        var otherDay = today.AddDays(today.Day == 1 ? 1 : -1);
        WorkHourEntry Seed(DateTime date, string project, int units, string remark)
        {
            var entry = new WorkHourEntry
            {
                WorkDate = date, ProjectNumber = project, Discipline = "管道",
                WorkActivity = "设计", HourUnits = units, Remark = remark
            };
            WaitForTask(repository.UpsertAsync(entry));
            return entry;
        }
        var chosen = Seed(today, "P-2026-018", 250, "调整泵房管线标高");
        Seed(otherDay, chosen.ProjectNumber, 175, "绘制支架详图");
        var single = Seed(otherDay, "P-2026-012", 125, "核对设备接口");
        vm.Invalidate();
        WaitForTask(vm.EnsureLoadedAsync());
        DoEvents();
        var grid = (DataGrid)view.FindName("SummaryGrid");
        var group = vm.Summaries.Single(item => item.EntryCount == 2);
        var row = Assert.IsType<DataGridRow>(grid.ItemContainerGenerator.ContainerFromItem(group));
        void Click(UIElement source) => source.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = Mouse.PreviewMouseUpEvent
        });
        Click(FindVisualChild<DataGridColumnHeader>(grid)!);
        Assert.Null(vm.SelectedSummary);
        SavePreview(window, "Hours-groups");
        Click(FindVisualChild<DataGridCell>(row)!);
        WaitUntil(() => IsVisibleText(view, chosen.Remark));
        Assert.Equal(group, vm.SelectedSummary);
        var list = (ListBox)view.FindName("EntryList");
        Assert.Equal(2, list.Items.Count);
        SavePreview(window, "Hours-entries");

        void Edit(Button button, WorkHourEntry expected, bool save)
        {
            Assert.True(button.IsEnabled);
            Exception? failure = null;
            bool opened = false;
            window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
            {
                var dialog = Application.Current.Windows.OfType<WorkHourEntryDialog>().SingleOrDefault();
                if (dialog is null) return;
                try
                {
                    opened = true;
                    Assert.True(IsVisibleText(dialog, "编辑人工时"));
                    Assert.Equal(expected.WorkDate, ((DatePicker)dialog.FindName("WorkDatePicker")).SelectedDate);
                    Assert.Equal(expected.Remark, ((TextBox)dialog.FindName("RemarkTextBox")).Text);
                    if (save)
                    {
                        WaitUntil(() => ((Grid)dialog.FindName("DialogChrome")).Opacity >= 0.99);
                        ((TextBox)dialog.FindName("HoursTextBox")).Text = "3.25";
                        SavePreview(dialog, "Hours-edit");
                    }
                    FindButtons(dialog).Single(b => b.IsVisible && Equals(b.Content, save ? "保存" : "取消"))
                        .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
                catch (Exception ex)
                {
                    failure = ex;
                    FindButtons(dialog).FirstOrDefault(b => b.IsVisible && Equals(b.Content, "取消"))
                        ?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    if (dialog.IsVisible) dialog.Close();
                }
            });
            button.Command.Execute(button.CommandParameter);
            WaitUntil(() => !vm.IsLoading);
            if (failure is not null) throw failure;
            Assert.True(opened);
            DoEvents();
        }

        Edit(FindButtons(list).Single(b => b.CommandParameter is WorkHourEntry item && item.Id == chosen.Id), chosen, true);
        Assert.Equal(625, vm.TotalHourUnits);
        Assert.Equal(500, vm.SelectedSummary?.TotalHourUnits);
        Assert.True(IsVisibleText(list, "3.25 小时"));
        Assert.Equal(today, main.Calendar.SelectedCalendarDate);
        Assert.Equal(325, Assert.Single(main.Calendar.SelectedCalendarWorkHours).HourUnits);
        var back = (Button)view.FindName("BackToSummaries");
        back.Command.Execute(null);
        DoEvents();
        Assert.True(grid.IsVisible);
        Edit(FindButtons(view).Single(b => b.CommandParameter is WorkHourSummaryItem { EntryCount: 1 }), single, false);
        Assert.Equal(625, vm.TotalHourUnits);
        Assert.Null(vm.SelectedSummary);
    }

    private static void VerifyCalendarChipRefresh(MainWindowViewModel vm, CalendarView calendarView)
    {
        // 回看板视图，创建一个无日期任务并赋予今天的日期
        vm.ChangeFilterCommand.Execute("Board");
        DoEvents();
        vm.Board.CreateTaskCommand.Execute(KanbanColumnKind.Todo);
        DoEvents();

        var task = vm.Board.AllTasks.FirstOrDefault(item => item.Title == "新任务");
        Assert.NotNull(task);
        task.StartDate = DateTime.Today;
        task.EndDate = DateTime.Today;

        // 切到日历视图：芯片应显示任务标题
        vm.ChangeFilterCommand.Execute("Calendar");
        WaitUntil(() => IsVisibleText(calendarView, "新任务"));

        // 有搜索词时，标题变化会触发日历刷新链（ShouldRefreshCalendarForTaskChange 返回 true）；
        // UpdatedAt 变化应触发网格重建，芯片立即显示新标题而不是旧快照。
        vm.SearchText = "任务";
        WaitUntil(() => IsVisibleText(calendarView, "新任务"));
        task.Title = "日历冒烟-已改";
        WaitUntil(() => IsVisibleText(calendarView, "日历冒烟-已改"));
        Assert.False(IsVisibleText(calendarView, "新任务"), "旧标题不应继续显示");
    }

    private static void VerifyDesignConditionPageAndCalendar(MainWindowViewModel vm, DesignConditionView designConditionView, CalendarView calendarView)
    {
        vm.SearchText = string.Empty;
        vm.ChangeFilterCommand.Execute("DesignConditions");
        WaitUntil(() => IsVisibleText(designConditionView, "设计文件记录"));
        Assert.True(IsVisibleText(designConditionView, "图纸量记录"));
        Assert.True(IsVisibleText(designConditionView, "新增图纸量记录"));
        Assert.True(IsVisibleText(designConditionView, "提出设计条件归档"));
        Assert.True(IsVisibleText(designConditionView, "接受设计条件存档"));
        var archiveTabs = FindVisualChild<TabControl>(designConditionView);
        Assert.NotNull(archiveTabs);
        Assert.Equal(3, archiveTabs.Items.Count);
        Assert.Equal(0, archiveTabs.SelectedIndex);
        VerifyDrawingRecords(vm, designConditionView, archiveTabs);
        archiveTabs.SelectedIndex = 1;
        DoEvents();
        Assert.True(IsVisibleText(designConditionView, vm.DesignConditions.NewConditionLabel), "设计条件页面应提供创建入口");
        Assert.True(IsVisibleText(designConditionView, "图纸量汇总"), "设计条件页面应提供汇总入口");

        var repository = App.Services.GetRequiredService<DesignConditionRepository>();
        WaitForTask(repository.UpsertAsync(new DesignConditionEntry
        {
            ProjectNumber = "UI100",
            IssuingDiscipline = "工艺",
            ReceivingDiscipline = "设备",
            Receiver = "测试人员",
            IssuedDate = DateTime.Today,
            ConditionName = "日历设计条件",
            Revision = "A",
            DrawingSize = "A1|A4",
            DrawingCounts = "1|2",
            DrawingCount = 3,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now
        }));
        WaitForTask(vm.DesignConditions.ReloadAsync());
        WaitUntil(() => IsVisibleText(designConditionView, "A1 × 1 · A4 × 2"));

        var received = new DesignConditionEntry
        {
            ArchiveKind = DesignConditionArchiveKind.Received,
            ProjectNumber = "UI200",
            IssuingDiscipline = "设备",
            ReceivingDiscipline = "工艺",
            Receiver = "接收测试",
            IssuedDate = DateTime.Today.AddDays(-2),
            ReceivedDate = DateTime.Today.AddDays(1),
            ConditionName = "接受归档界面验证",
            DrawingSize = "A1",
            DrawingCounts = "2",
            DrawingCount = 2
        };
        WaitForTask(repository.UpsertAsync(received));
        WaitForTask(vm.DesignConditions.ReloadAsync());
        vm.DesignConditions.SelectedProject = "UI100";
        vm.DesignConditions.Keyword = "日历";
        DoEvents();
        archiveTabs.SelectedIndex = 2;
        DoEvents();
        Assert.Equal(DesignConditionArchiveKind.Received, vm.DesignConditions.SelectedArchiveKind);
        Assert.Equal(string.Empty, vm.DesignConditions.SelectedProject);
        Assert.Equal(string.Empty, vm.DesignConditions.Keyword);
        WaitUntil(() => IsVisibleText(designConditionView, received.ConditionName));
        Assert.False(IsVisibleText(designConditionView, "日历设计条件"));
        Assert.Equal(2, vm.DesignConditions.TotalDrawingCount);
        vm.DesignConditions.SelectedProject = "UI200";
        DoEvents();
        archiveTabs.SelectedIndex = 1;
        DoEvents();
        Assert.Equal(DesignConditionArchiveKind.Issued, vm.DesignConditions.SelectedArchiveKind);
        Assert.Equal("UI100", vm.DesignConditions.SelectedProject);
        Assert.Equal("日历", vm.DesignConditions.Keyword);
        Assert.False(IsVisibleText(designConditionView, received.ConditionName));
        vm.DesignConditions.ClearFiltersCommand.Execute(null);

        vm.ChangeFilterCommand.Execute("Calendar");
        WaitForTask(vm.Calendar.DesignConditions.LoadRangeAsync(DateTime.Today.AddDays(-10), DateTime.Today.AddDays(31)));
        WaitForTask(vm.Calendar.DesignConditions.LoadSelectedDateAsync(DateTime.Today));
        WaitUntil(() => IsVisibleText(calendarView, "日历设计条件"));
        Assert.True(IsVisibleText(calendarView, "设计条件"), "日历详情应显示设计条件区域");
        Assert.DoesNotContain(vm.Calendar.DesignConditions.SelectedEntries, item => item.Id == received.Id);
        WaitForTask(vm.Calendar.DesignConditions.LoadSelectedDateAsync(received.ReceivedDate.Value));
        WaitUntil(() => IsVisibleText(calendarView, received.ConditionName));
        Assert.True(IsVisibleText(calendarView, "接受"));
        WaitForTask(vm.Calendar.DesignConditions.LoadSelectedDateAsync(DateTime.Today));
    }

    private static void VerifyDrawingRecords(MainWindowViewModel main, DesignConditionView view, TabControl tabs)
    {
        var window = Window.GetWindow(view);
        var vm = main.DesignConditions.Drawings;
        var create = (Button)view.FindName("CreateRecord");
        var export = (Button)view.FindName("ExportRecords");
        var grid = (DataGrid)view.FindName("DrawingTable");
        WaitUntil(() => create.IsEnabled);
        App.Services.GetRequiredService<NotificationService>().Notify(string.Empty);
        Assert.Same(vm.NewCommand, create.Command);
        Assert.Same(vm.ExportCommand, export.Command);
        Assert.False(export.IsEnabled);
        Assert.True(IsVisibleText(view, "暂无图纸量记录"));
        var emptyAction = (Button)view.FindName("DrawingEmptyAction");
        Assert.Same(vm.NewCommand, emptyAction.Command);
        Assert.True(emptyAction.ActualWidth >= 140);
        SavePreview(window, "Drawings-empty");

        var editor = new DrawingRecordEditorViewModel(null, [], []);
        var dialog = new DrawingRecordEditorDialog(editor) { Owner = window };
        Exception? failure = null;
        dialog.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
        {
            try
            {
                var project = (ComboBox)dialog.FindName("ProjectInput");
                var discipline = (ComboBox)dialog.FindName("DisciplineInput");
                var role = (ListBox)dialog.FindName("ResponsibilityInput");
                var specs = (DrawingSpecificationEditor)dialog.FindName("Specifications");
                var rows = (DataGrid)specs.FindName("DrawingGrid");
                Assert.Equal("图纸名称", rows.Columns[0].Header);
                Assert.Equal("图幅", rows.Columns[1].Header);
                Assert.Null(dialog.FindName("DrawingNameInput"));
                T Field<T>(int index, string name) where T : FrameworkElement =>
                    FindVisualChildren<T>(rows).Single(c => c.Name == name && c.DataContext == editor.DrawingRows[index]);
                var signed = Field<DatePicker>(0, "SignedDateInput");
                var issue = Field<DatePicker>(0, "IssueDateInput");
                Assert.Null(signed.SelectedDate);
                Assert.Null(issue.SelectedDate);
                ((ComboBox)dialog.FindName("YearInput")).SetCurrentValue(ComboBox.TextProperty, "2026");
                project.SetCurrentValue(ComboBox.TextProperty, "P-2026-018");
                discipline.SetCurrentValue(ComboBox.TextProperty, "管道");
                Assert.Equal(4, role.Items.Count);
                role.SetCurrentValue(Selector.SelectedItemProperty, "校核");
                Field<TextBox>(0, "DrawingNameInput").SetCurrentValue(TextBox.TextProperty, "泵房管道布置图");
                signed.SetCurrentValue(DatePicker.SelectedDateProperty, new DateTime(2026, 12, 28));
                issue.SetCurrentValue(DatePicker.SelectedDateProperty, new DateTime(2027, 1, 4));
                DoEvents();
                Assert.Equal(new DateTime(2026, 12, 28), editor.DrawingRows[0].SignedDate);
                Assert.Equal(new DateTime(2027, 1, 4), editor.DrawingRows[0].IssueDate);
                var clear = Field<Button>(0, "ClearIssueDate");
                Assert.True(clear.IsVisible);
                clear.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                DoEvents();
                Assert.Null(editor.DrawingRows[0].IssueDate);
                Assert.False(clear.IsVisible);
                Assert.Equal(new DateTime(2026, 12, 28), editor.DrawingRows[0].SignedDate);
                Field<ComboBox>(0, "SizePicker").SetCurrentValue(Selector.SelectedItemProperty, "A1");
                Field<TextBox>(0, "CountInput").SetCurrentValue(TextBox.TextProperty, "3");
                Assert.Equal(3, editor.TotalDrawingCount);
                var add = (Button)specs.FindName("AddRowButton");
                add.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                DoEvents();
                Assert.Equal(2, rows.Items.Count);
                var name = Field<TextBox>(1, "DrawingNameInput");
                Assert.True(name.IsKeyboardFocusWithin, "新增图纸后应定位到新行的名称输入框");
                name.SetCurrentValue(TextBox.TextProperty, "装置区管道平面图");
                Field<ComboBox>(1, "SizePicker").SetCurrentValue(Selector.SelectedItemProperty, "A1");
                Field<TextBox>(1, "CountInput").SetCurrentValue(TextBox.TextProperty, "5");
                Field<DatePicker>(1, "SignedDateInput").SetCurrentValue(DatePicker.SelectedDateProperty, new DateTime(2026, 11, 2));
                Field<DatePicker>(1, "IssueDateInput").SetCurrentValue(DatePicker.SelectedDateProperty, new DateTime(2026, 11, 5));
                var third = editor.AddDrawingRow();
                third.DrawingName = "管道支架详图";
                third.DrawingSize = "A3";
                third.DrawingCountText = "5";
                third.IssueDate = new DateTime(2026, 12, 12);
                var fourth = editor.AddDrawingRow();
                fourth.DrawingName = "厂区管廊总布置图";
                fourth.DrawingSize = "A0";
                fourth.DrawingCountText = "2";
                DoEvents();
                Assert.Equal(13.25m, editor.TotalFoldedA1);
                Assert.True(dialog.ActualWidth <= 1100 && dialog.ActualHeight <= 720);
                Assert.True(FindVisualChild<ScrollViewer>(rows)!.ScrollableWidth <= 1);
                var clip = Assert.IsType<RectangleGeometry>(rows.Clip);
                Assert.Equal(rows.RenderSize, clip.Rect.Size);
                Assert.True(clip.RadiusX > 0 && clip.RadiusY > 0);
                SavePreview(dialog, "Drawings-editor");
                main.Settings.Theme.SetTheme(AppTheme.Dark, persist: false);
                issue.SetCurrentValue(DatePicker.SelectedDateProperty, new DateTime(2027, 1, 4));
                DoEvents();
                SavePreview(dialog, "Drawings-editor-dark");
                main.Settings.Theme.SetTheme(AppTheme.Light, persist: false);
                for (var i = 0; i < 6; i++) editor.AddDrawingRow().DrawingSize = "A1";
                add.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                DoEvents();
                Assert.True(Field<TextBox>(10, "DrawingNameInput").IsKeyboardFocusWithin);
                Assert.True(FindVisualChild<ScrollViewer>(rows)!.ScrollableWidth <= 1);
                while (editor.DrawingRows.Count > 4)
                    editor.RemoveDrawingRowCommand.Execute(editor.DrawingRows[^1]);
                DoEvents();
                ((Button)dialog.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            catch (Exception ex) { failure = ex; }
            finally { if (dialog.IsVisible) dialog.Close(); }
        });
        var saved = dialog.ShowDialog();
        if (failure is not null) throw new Exception("图纸量弹窗验证失败", failure);
        Assert.True(saved, editor.ValidationMessage);
        var first = Assert.IsType<DrawingRecord>(editor.Result);
        Assert.Equal("校核", first.Responsibility);
        Assert.Equal(2026, first.Year);
        Assert.Equal(4, first.DrawingSpecifications.Count);
        Assert.Equal("泵房管道布置图", first.DrawingSpecifications[0].DrawingName);
        Assert.Equal(new DateTime(2027, 1, 4), first.DrawingSpecifications[0].IssueDate);
        Assert.Equal(new DateTime(2026, 11, 5), first.DrawingSpecifications[1].IssueDate);
        Assert.Null(first.DrawingSpecifications[3].SignedDate);
        Assert.Null(first.DrawingSpecifications[3].IssueDate);
        var repo = App.Services.GetRequiredService<DrawingRecordRepository>();
        WaitForTask(repo.SaveAsync(first));
        WaitForTask(repo.SaveAsync(first with { Id = Guid.NewGuid(), UpdatedAt = first.UpdatedAt.AddHours(-1),
            ProjectNumber = "P-2026-015", Responsibility = "设计", DrawingSpecifications = [new("A1", 12, "公用工程管道轴测图")] }));
        WaitForTask(repo.SaveAsync(first with { Id = Guid.NewGuid(), UpdatedAt = first.UpdatedAt.AddHours(-2),
            ProjectNumber = "P-2026-012", Responsibility = "审核", Discipline = "设备", DrawingSpecifications = [new("A2", 7, "换热器总装图")] }));
        WaitForTask(repo.SaveAsync(first with { Id = Guid.NewGuid(), UpdatedAt = first.UpdatedAt.AddHours(-3),
            ProjectNumber = "P-2025-022", Responsibility = "审定", Year = 2025, DrawingSpecifications = [new("A1+0.25", 3)] }));
        WaitForTask(main.DesignConditions.ReloadAsync());
        WaitUntil(() => grid.IsVisible && grid.Items.Count == 4 && export.IsEnabled);
        grid.SelectedIndex = 0;
        DoEvents();
        Assert.Equal("图纸名称", grid.Columns[4].Header);
        Assert.Equal("图幅与数量", grid.Columns[5].Header);
        Assert.Equal(4, vm.TotalRecordCount);
        SavePreview(window, "Drawings-list");
        var lines = Assert.Single(FindVisualChildren<DataGrid>(grid), c => c != grid && c.IsVisible);
        Assert.Equal(4, lines.Items.Count);
        Assert.Equal("图纸名称", lines.Columns[0].Header);
        Assert.True(lines.Columns[0].ActualWidth > 150, $"图纸明细列宽异常 {lines.Columns[0].ActualWidth}");
        Assert.True(IsVisibleText(lines, first.DrawingSpecifications[0].DrawingName));
        Assert.True(IsVisibleText(lines, first.DrawingSpecifications[1].DrawingName));
        Assert.True(IsVisibleText(lines, "2027-01-04"));
        Assert.True(IsVisibleText(grid, "编辑"));
        var year = (ComboBox)view.FindName("DrawingYear");
        year.SetCurrentValue(Selector.SelectedItemProperty, "2025");
        DoEvents();
        Assert.Equal(3, vm.TotalDrawingCount);
        Assert.Single(vm.Entries);
        year.SetCurrentValue(Selector.SelectedItemProperty, "");
        var filter = (ComboBox)view.FindName("DrawingRole");
        Assert.True(IsVisibleText(filter, "全部"));
        filter.SetCurrentValue(Selector.SelectedItemProperty, "校核");
        DoEvents();
        Assert.Single(vm.Entries);
        Assert.Equal(13.25m, vm.TotalFoldedA1);
        var summary = (RadioButton)view.FindName("ShowTotals");
        summary.Command.Execute(summary.CommandParameter);
        WaitUntil(() => grid.Items.Count == 1);
        Assert.Equal(1, Assert.IsType<DrawingRecordSummary>(grid.Items[0]).RecordCount);
        Assert.Equal(Visibility.Collapsed, grid.Columns[4].Visibility);
        tabs.SelectedIndex = 2;
        DoEvents();
        Assert.NotSame(vm.ExportCommand, export.Command);
        tabs.SelectedIndex = 0;
        DoEvents();
        Assert.True(summary.IsChecked);
        Assert.Equal("校核", filter.SelectedItem);
        vm.ClearFiltersCommand.Execute(null);
        DoEvents();
        Assert.Equal(4, grid.Items.Count);
        SavePreview(window, "Drawings-summary");
        Assert.True(IsVisibleText(grid, "记录数"));
        var directory = Environment.GetEnvironmentVariable("KANBAN_UI_PREVIEW_DIR");
        if (!string.IsNullOrWhiteSpace(directory))
            WaitForTask(App.Services.GetRequiredService<DrawingRecordExportService>()
                .ExportAsync(Path.Combine(directory, "Drawings-sample.xlsx"), vm.Entries));
        main.Settings.Theme.SetTheme(AppTheme.Dark, persist: false);
        window.Width = 1100;
        window.Height = 720;
        DoEvents();
        Assert.True(grid.Columns.Where(column => column.Visibility == Visibility.Visible).Sum(column => column.ActualWidth) <= grid.ActualWidth + 1);
        Assert.NotNull(grid.ItemContainerGenerator.ContainerFromIndex(3));
        SavePreview(window, "Drawings-summary-dark");
        vm.SetViewCommand.Execute("List");
        DoEvents();
        Assert.Equal(Visibility.Visible, grid.Columns[4].Visibility);
        grid.SelectedIndex = 0;
        DoEvents();
        Assert.True(grid.Columns.Sum(column => column.ActualWidth) <= grid.ActualWidth + 1);
        SavePreview(window, "Drawings-list-dark");
        var scrolling = FindVisualChild<ScrollViewer>(grid)!;
        Assert.True(scrolling.ScrollableWidth <= 1,
            $"图纸量列表出现横向滚动，列宽总计 {grid.Columns.Sum(c => c.ActualWidth)}，可用宽度 {scrolling.ViewportWidth}，溢出 {scrolling.ScrollableWidth}。");
        main.Settings.Theme.SetTheme(AppTheme.Light, persist: false);
        window.Width = 1512;
        window.Height = 900;
        DoEvents();
    }

    private static void VerifyReviewOpinions(MainWindow window, MainWindowViewModel main)
    {
        var tabs = FindButtons(FindVisualChild<TopNavControl>(window)!);
        var tab = tabs[tabs.FindIndex(button => Equals(button.CommandParameter, "DesignConditions")) + 1];
        Assert.Equal("校核/审核意见", tab.Content);
        tab.Command.Execute(tab.CommandParameter);
        var vm = main.ReviewOpinions;
        var view = FindVisualChild<ReviewOpinionsView>(window)!;
        WaitUntil(() => view.IsVisible && vm.IsLoaded && IsVisibleText(view, "暂无意见记录"));
        Assert.False(main.IsWorkspaceFilterVisible || main.IsBoardViewVisible);
        var project = (TextBox)view.FindName("ProjectInput");
        var discipline = (ComboBox)view.FindName("DisciplineInput");
        var role = (ComboBox)view.FindName("RoleInput");
        var designFile = (TextBox)view.FindName("DesignFileNameInput");
        var reviewDate = (DatePicker)view.FindName("ReviewDateInput");
        var content = (TextBox)view.FindName("ContentInput");
        var save = (Button)view.FindName("SaveButton");
        Assert.Equal(DateTime.Today, reviewDate.SelectedDate);
        Assert.False(save.IsEnabled);
        Assert.True(IsVisibleText(view, vm.SaveHint));
        Assert.False(designFile.AcceptsReturn);
        Assert.True(content.AcceptsReturn);
        Assert.Equal(new[] { "校核", "审核" }, role.Items.Cast<string>());
        Assert.Contains("管道", discipline.Items.Cast<string>());
        SavePreview(window, "ReviewOpinions-empty");

        void Add(string number, string field, string responsibility, string text, string fileName = "")
        {
            project.SetCurrentValue(TextBox.TextProperty, number);
            discipline.IsDropDownOpen = true;
            DoEvents();
            Assert.True(((Popup)discipline.Template.FindName("PART_Popup", discipline)).IsOpen);
            discipline.SelectedItem = field;
            discipline.IsDropDownOpen = false;
            role.SetCurrentValue(Selector.SelectedItemProperty, responsibility);
            designFile.SetCurrentValue(TextBox.TextProperty, fileName);
            content.SetCurrentValue(TextBox.TextProperty, text);
            DoEvents();
            Assert.Equal(field, vm.Discipline);
            Assert.Equal(responsibility, vm.Role);
            Assert.Equal(fileName, vm.DesignFileName);
            Assert.True(save.IsEnabled);
            Assert.True(IsVisibleText(view, vm.SaveHint));
            if (responsibility == "审核") SavePreview(window, "ReviewOpinions-entry");
            save.Command.Execute(save.CommandParameter);
            WaitUntil(() => IsVisibleText(view, number));
            Assert.Equal(fileName, Assert.Single(vm.Opinions, opinion => opinion.ProjectNumber == number).DesignFileName);
            if (fileName.Length > 0) Assert.True(IsVisibleText(view, fileName));
            Assert.Empty(designFile.Text);
            Assert.Empty(content.Text);
        }

        const string originalFile = "U100-PL-028 A区管道布置图.dwg";
        const string revisedFile = "U100-PL-028 A区管道布置图 B版.dwg";
        Add("P-2026-012", "工艺", "校核", "请核对流程图与设备表中的泵位号。");
        var reviewDay = DateTime.Today.AddDays(-3);
        reviewDate.SetCurrentValue(DatePicker.SelectedDateProperty, reviewDay);
        Add("P-2026-018", "管道", "审核", "1. 补充管架处的管底标高。\r\n2. 核对 A 区管线与设备检修通道的净距。", originalFile);
        Assert.Equal(DateTime.Today, reviewDate.SelectedDate);
        Assert.True(IsVisibleText(view, $"校审日期 {reviewDay:yyyy-MM-dd}"));
        var search = (SearchBoxControl)view.FindName("OpinionSearch");
        var searchText = FindVisualChild<TextBox>(search)!;
        searchText.SetCurrentValue(TextBox.TextProperty, "pl-028");
        DoEvents();
        Assert.Equal(originalFile, Assert.Single(vm.Opinions).DesignFileName);
        searchText.SetCurrentValue(TextBox.TextProperty, "管架");
        DoEvents();
        var item = Assert.Single(vm.Opinions);
        var row = FindButtons(view).Single(button => Equals(button.CommandParameter, item));
        row.Command.Execute(row.CommandParameter);
        FindButtons(search).Single().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        DoEvents();
        Assert.Equal(2, vm.Opinions.Count);
        Assert.Equal(item.Content, content.Text);
        Assert.Equal(item.Discipline, discipline.Text);
        Assert.Equal(item.Role, role.SelectedItem);
        Assert.Equal(originalFile, designFile.Text);
        Assert.Equal(reviewDay, reviewDate.SelectedDate);
        Assert.False(save.IsEnabled);
        var dateText = (DatePickerTextBox)reviewDate.Template.FindName("PART_TextBox", reviewDate);
        dateText.Text = "2026-02-30";
        dateText.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Assert.Null(vm.ReviewDate);
        Assert.False(save.IsEnabled);
        reviewDate.SetCurrentValue(DatePicker.SelectedDateProperty, reviewDay);
        Assert.False(vm.HasChanges);
        designFile.SetCurrentValue(TextBox.TextProperty, revisedFile);
        DoEvents();
        Assert.True(save.IsEnabled);
        content.AppendText("\r\n3. 补充支架编号。");
        main.ChangeFilterCommand.Execute("Board");
        main.ChangeFilterCommand.Execute("ReviewOpinions");
        DoEvents();
        Assert.True(save.IsEnabled);
        Assert.Equal(revisedFile, designFile.Text);
        Assert.EndsWith("补充支架编号。", content.Text);
        save.Command.Execute(null);
        WaitUntil(() => !vm.IsEditing);
        vm.Invalidate();
        WaitForTask(vm.EnsureLoadedAsync());
        var updated = Assert.Single(vm.Opinions, opinion => opinion.Id == item.Id);
        Assert.Equal(revisedFile, updated.DesignFileName);
        Assert.Equal(reviewDay, updated.ReviewDate);
        Assert.EndsWith("补充支架编号。", updated.Content);
        vm.OpenCommand.Execute(updated);
        DoEvents();
        Assert.Equal(revisedFile, designFile.Text);
        Assert.True(IsVisibleText(view, revisedFile));
        var longText = string.Join("\r\n", Enumerable.Range(1, 80).Select(n => $"第 {n} 项，复核管线标高及对应的剖面图。"));
        content.SetCurrentValue(TextBox.TextProperty, longText);
        DoEvents();
        Assert.True(content.ExtentHeight > content.ViewportHeight);
        content.ScrollToEnd();
        DoEvents();
        Assert.True(content.VerticalOffset > 0);
        Assert.True(save.IsVisible && save.IsEnabled);
        content.SetCurrentValue(TextBox.TextProperty, updated.Content);
        DoEvents();
        Assert.False(vm.HasChanges);
        SavePreview(window, "ReviewOpinions-edit");
    }

    private static void VerifyReviewTree(MainWindow window, MainWindowViewModel main)
    {
        var vm = main.ReviewOpinions;
        var view = FindVisualChild<ReviewOpinionsView>(window)!;
        var history = (TreeView)view.FindName("History");
        var expandAll = (Button)view.FindName("ExpandAll");
        var collapseAll = (Button)view.FindName("CollapseAll");
        var repository = App.Services.GetRequiredService<ReviewOpinionRepository>();
        var yesterday = DateTime.Today.AddDays(-1);
        void Seed(string project, string discipline, string role, string file, string text, int hour)
        {
            var time = yesterday.AddHours(hour);
            WaitForTask(repository.UpsertAsync(new ReviewOpinion(Guid.NewGuid(), project, discipline, role, text, time, time, file)));
        }
        Seed("P-2026-018", "管道", "校核", "U100-PL-027 泵房配管详图.dwg", "核对泵出口管线的支架编号，补充剖面索引。", 15);
        Seed("P-2026-018", "工艺", "校核", "U100-PID-012 冷却水系统流程图.dwg", "回水总管的管径请与材料表保持一致。", 11);
        Seed("P-2026-006", "设备", "审核", "", "请确认换热器检修空间。", 17);
        vm.Invalidate();
        WaitForTask(vm.EnsureLoadedAsync());
        DoEvents();
        Assert.Equal(3, history.Items.Count);
        var first = Assert.IsType<TreeViewItem>(history.ItemContainerGenerator.ContainerFromIndex(0));
        Assert.Equal("P-2026-018", Assert.IsType<ReviewProjectGroup>(first.DataContext).ProjectNumber);
        Assert.True(first.IsExpanded);
        Assert.Equal(2, first.Items.Count);
        var discipline = Assert.IsType<TreeViewItem>(first.ItemContainerGenerator.ContainerFromIndex(0));
        Assert.Equal(2, discipline.Items.Count);
        var header = Assert.IsType<ToggleButton>(discipline.Template.FindName("PART_Header", discipline));
        header.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        DoEvents();
        Assert.False(vm.Projects[0].Disciplines[0].IsExpanded);
        Assert.False(IsVisibleText(history, "U100-PL-027 泵房配管详图.dwg"));
        vm.SearchText = "PL-027";
        DoEvents();
        Assert.True(IsVisibleText(history, "U100-PL-027 泵房配管详图.dwg"));
        vm.SearchText = string.Empty;
        DoEvents();
        Assert.False(IsVisibleText(history, "U100-PL-027 泵房配管详图.dwg"));
        Assert.True(expandAll.IsEnabled && collapseAll.IsEnabled);
        expandAll.Command.Execute(null);
        DoEvents();
        Assert.False(expandAll.IsEnabled);
        Assert.True(IsVisibleText(history, "U100-PL-027 泵房配管详图.dwg"));
        collapseAll.Command.Execute(null);
        DoEvents();
        Assert.False(collapseAll.IsEnabled);
        Assert.All(vm.Projects, project => Assert.False(project.IsExpanded));
        Assert.False(IsVisibleText(history, "U100-PL-027 泵房配管详图.dwg"));
        SavePreview(window, "ReviewHistory-collapsed");
        expandAll.Command.Execute(null);
        foreach (var project in vm.Projects.Skip(1)) project.IsExpanded = false;
        DoEvents();
        var audit = Assert.Single(vm.Projects[0].Disciplines[0].Opinions, entry => entry.Role == "审核");
        var row = FindButtons(history).Single(button => Equals(button.CommandParameter, audit));
        row.Command.Execute(row.CommandParameter);
        DoEvents();
        Assert.Equal(audit.Id, vm.EditingId);
        Assert.True(IsVisibleText(history, "编辑中"));
        var cards = FindVisualChildren<Border>(history).Where(b => b.Name == "OpinionCard" && b.IsVisible).ToArray();
        Assert.Equal(3, cards.Length);
        foreach (var card in cards)
        {
            var role = ((ReviewOpinion)card.DataContext).Role;
            Assert.Same(window.FindResource(role == "校核" ? "ReviewCheckSurfaceBrush" : "ReviewAuditSurfaceBrush"), card.Background);
        }
        Assert.Equal(0, FindVisualChild<ScrollViewer>(history)!.ScrollableWidth);
        SavePreview(window, "ReviewHistory");
        var theme = main.Settings.Theme;
        theme.SetTheme(AppTheme.Dark, persist: false);
        DoEvents();
        SavePreview(window, "ReviewHistory-dark");
        theme.SetTheme(AppTheme.Light, persist: false);

        // Exercise recycled branches without inserting the long history into the test database.
        var scroll = FindVisualChild<ScrollViewer>(history)!;
        var many = ReviewProjectGroup.GroupOpinions(Enumerable.Range(1, 100).Select(n =>
            audit with { Id = Guid.NewGuid(), ProjectNumber = $"P-{n}", DesignFileName = new string('A', 180) + ".dwg" }));
        history.SetCurrentValue(ItemsControl.ItemsSourceProperty, many);
        DoEvents();
        Assert.True(scroll.ScrollableHeight > 0);
        Assert.True(FindVisualChildren<TreeViewItem>(history).Count() < 100);
        scroll.ScrollToEnd();
        WaitUntil(() => IsVisibleText(history, "P-1"));
        Assert.Equal(0, scroll.ScrollableWidth);
        scroll.ScrollToTop();
        WaitUntil(() => IsVisibleText(history, "P-100"));
        history.GetBindingExpression(ItemsControl.ItemsSourceProperty)!.UpdateTarget();
        DoEvents();
        Assert.Same(vm.Projects, history.ItemsSource);
    }

    private static void VerifyUnifiedBackupRoundTrip()
    {
        var sourceRoot = Path.Combine(Path.GetTempPath(), "KanbanForOne.UiSmoke", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sourceRoot);
        try
        {
            var taskRepository = App.Services.GetRequiredService<TaskRepository>();
            var attachmentRepository = App.Services.GetRequiredService<AttachmentRepository>();
            var attachmentStorage = App.Services.GetRequiredService<AttachmentStorageService>();
            var designRepository = App.Services.GetRequiredService<DesignConditionRepository>();
            var designAttachmentRepository = App.Services.GetRequiredService<DesignConditionAttachmentRepository>();
            var designStorage = App.Services.GetRequiredService<DesignConditionAttachmentStorageService>();
            var backup = App.Services.GetRequiredService<UnifiedBackupService>();
            var opinions = App.Services.GetRequiredService<ReviewOpinionRepository>();
            var savedOpinions = WaitForTask(opinions.GetAllAsync());
            Assert.Equal(2, savedOpinions.Count);
            var namedOpinion = Assert.Single(savedOpinions, opinion => opinion.DesignFileName.Length > 0);

            var task = new TaskItem
            {
                Title = "完整备份-核心数据",
                Status = KanbanForOne.Models.TaskStatus.Todo,
                Priority = TaskPriority.Medium
            };
            WaitForTask(taskRepository.UpsertAsync(task));
            var coreSource = Path.Combine(sourceRoot, "core.txt");
            File.WriteAllText(coreSource, "core attachment");
            var coreAttachment = Assert.Single(WaitForTask(
                attachmentStorage.CopyFilesAsync(AttachmentOwnerType.Task, task.Id, [coreSource])));
            WaitForTask(attachmentRepository.AddRangeAsync([coreAttachment]));

            var design = new DesignConditionEntry
            {
                ArchiveKind = DesignConditionArchiveKind.Received,
                ReceivedDate = DateTime.Today.AddDays(1),
                ProjectNumber = "BACKUP100",
                IssuingDiscipline = "工艺",
                ReceivingDiscipline = "管道",
                Receiver = "恢复测试",
                IssuedDate = DateTime.Today,
                ConditionName = "完整备份-设计条件",
                Revision = "A",
                DrawingSize = "A1",
                DrawingCount = 1,
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now
            };
            WaitForTask(designRepository.UpsertAsync(design));
            var designSource = Path.Combine(sourceRoot, "design.dwg");
            File.WriteAllText(designSource, "design attachment");
            var designAttachment = Assert.Single(WaitForTask(designStorage.CopyFilesAsync(design.Id, [designSource])));
            WaitForTask(designAttachmentRepository.AddRangeAsync([designAttachment]));

            var created = WaitForTask(backup.CreateBackupAsync());
            Assert.True(File.Exists(created.BackupPath));

            WaitForTask(attachmentRepository.DeleteByOwnerAsync(AttachmentOwnerType.Task, task.Id));
            WaitForTask(taskRepository.DeleteAsync(task.Id));
            WaitForTask(opinions.DeleteAsync(namedOpinion.Id));
            File.Delete(attachmentStorage.GetAbsolutePath(coreAttachment));
            var stagedDesignFiles = designStorage.StageConditionFolderDelete(design.Id);
            WaitForTask(designRepository.DeleteAsync(design.Id));
            DesignConditionAttachmentStorageService.CommitDelete(stagedDesignFiles);

            var restored = WaitForTask(backup.RestoreBackupAsync(created.BackupPath));
            Assert.True(File.Exists(restored.ProtectiveBackupPath));
            var restoredOpinions = WaitForTask(opinions.GetAllAsync());
            Assert.Equal(savedOpinions, restoredOpinions);
            Assert.Equal(namedOpinion.DesignFileName, Assert.Single(restoredOpinions, item => item.Id == namedOpinion.Id).DesignFileName);
            Assert.Contains(WaitForTask(taskRepository.GetAllAsync()), item => item.Id == task.Id);
            var restoredCoreAttachment = Assert.Single(
                WaitForTask(attachmentRepository.GetByOwnerIdsAsync(AttachmentOwnerType.Task, [task.Id])));
            Assert.True(File.Exists(attachmentStorage.GetAbsolutePath(restoredCoreAttachment)));
            var restoredDesign = Assert.Single(
                WaitForTask(designRepository.GetAllAsync()), item => item.Id == design.Id);
            Assert.Equal(DesignConditionArchiveKind.Received, restoredDesign.ArchiveKind);
            Assert.Equal(design.ReceivedDate, restoredDesign.ReceivedDate);
            Assert.True(File.Exists(designStorage.GetAbsolutePath(Assert.Single(restoredDesign.Attachments))));
        }
        finally
        {
            if (Directory.Exists(sourceRoot)) Directory.Delete(sourceRoot, recursive: true);
        }
    }

    private static void VerifyConditionRowActivation(MainWindowViewModel main, DesignConditionView view)
    {
        main.ChangeFilterCommand.Execute("DesignConditions");
        var dialogs = new RecordingConditionDialogs();
        var module = new DesignConditionViewModel(
            App.Services.GetRequiredService<DesignConditionDatabaseService>(),
            App.Services.GetRequiredService<DesignConditionRepository>(),
            App.Services.GetRequiredService<DesignConditionAttachmentStorageService>(),
            App.Services.GetRequiredService<DesignConditionOptionRepository>(),
            App.Services.GetRequiredService<DesignConditionExportService>(),
            App.Services.GetRequiredService<DesignConditionOperationCoordinator>(),
            App.Services.GetRequiredService<NotificationService>(), dialogs,
            App.Services.GetRequiredService<IFilePickerService>(),
            App.Services.GetRequiredService<DrawingRecordRepository>(),
            App.Services.GetRequiredService<DrawingRecordExportService>());
        var previousBinding = BindingOperations.GetBindingBase(view, FrameworkElement.DataContextProperty);
        var previousContext = view.DataContext;
        try
        {
            WaitForTask(module.EnsureLoadedAsync());
            module.SelectedArchiveKind = DesignConditionArchiveKind.Issued;
            view.DataContext = module;
            DoEvents();
            foreach (var mode in new[] { "List", "Summary" })
            {
                module.SetViewCommand.Execute(mode);
                DoEvents();
                var grid = FindVisualChildren<DataGrid>(view).Single(item => item.IsVisible);
                var entry = Assert.IsType<DesignConditionEntry>(grid.Items[0]);
                grid.SelectedItem = entry;
                grid.ScrollIntoView(entry);
                DoEvents();
                var row = Assert.IsType<DataGridRow>(grid.ItemContainerGenerator.ContainerFromItem(entry));
                var header = FindVisualChild<DataGridColumnHeader>(grid)!;
                var count = dialogs.Editors.Count;

                void DoubleClick(object source, MouseButton button = MouseButton.Left)
                {
                    grid.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button)
                    {
                        RoutedEvent = Control.MouseDoubleClickEvent,
                        Source = source
                    });
                    WaitUntil(() => module.OpenCommand.CanExecute(entry));
                    DoEvents();
                }
                DoubleClick(header);
                DoubleClick(grid);
                DoubleClick(row, MouseButton.Right);
                Assert.Equal(count, dialogs.Editors.Count);
                DoubleClick(row);
                Assert.Equal(count + 1, dialogs.Editors.Count);
                Assert.Equal(entry.Id, dialogs.Editors[^1].Id);

                grid.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(grid)!, 0, Key.Enter)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent
                });
                WaitUntil(() => module.OpenCommand.CanExecute(entry));
                Assert.Equal(count + 2, dialogs.Editors.Count);
            }
        }
        finally
        {
            if (previousBinding is not null) BindingOperations.SetBinding(view, FrameworkElement.DataContextProperty, previousBinding);
            else view.DataContext = previousContext;
            DoEvents();
        }
    }

    private static void VerifyConditionReviewScenarios(MainWindow window, MainWindowViewModel main, DesignConditionView view)
    {
        var module = main.DesignConditions;
        var repository = App.Services.GetRequiredService<DesignConditionRepository>();
        const string project = "P2026-INTERFACE-REVIEW-长项目编号";
        for (var index = 0; index < 16; index++)
            WaitForTask(repository.UpsertAsync(new DesignConditionEntry
            {
                ArchiveKind = DesignConditionArchiveKind.Received,
                ProjectNumber = project,
                ConditionName = $"{index + 1:00} · 装置设备基础与接口调整条件——包含管口方位、支架荷载和检修空间的补充说明",
                IssuingDiscipline = "设备专业（工艺装置接口组）",
                ReceivingDiscipline = "土建结构专业（基础设计组）",
                Receiver = "接口条件接收与复核负责人",
                IssuedDate = DateTime.Today.AddDays(-3),
                ReceivedDate = DateTime.Today,
                DrawingSize = "A0|A1|A2|A3|A4",
                DrawingCounts = "1|2|3|4|5",
                DrawingCount = 15
            }));
        WaitForTask(module.ReloadAsync());
        main.ChangeFilterCommand.Execute("DesignConditions");
        module.SelectedArchiveKind = DesignConditionArchiveKind.Received;
        module.ClearFiltersCommand.Execute(null);
        module.SelectedProject = project;
        module.IssuedStartDate = DateTime.Today.AddDays(-1);
        module.IssuedEndDate = DateTime.Today;
        var theme = App.Services.GetRequiredService<ThemeService>();
        foreach (var appearance in new[] { AppTheme.Light, AppTheme.Dark })
        {
            theme.SetTheme(appearance, persist: false);
            _previewPrefix = appearance == AppTheme.Dark ? "Dark-" : string.Empty;
            foreach (var width in new[] { 1100d, 1512d })
            {
                window.Width = width;
                window.Height = width == 1100 ? 720 : 900;
                module.SetViewCommand.Execute("List");
                DoEvents();
                foreach (var picker in FindVisualChildren<DatePicker>(view).Where(item => item.IsVisible))
                {
                    var textBox = (DatePickerTextBox)picker.Template.FindName("PART_TextBox", picker);
                    var textWidth = new FormattedText(textBox.Text, System.Globalization.CultureInfo.CurrentCulture,
                        FlowDirection.LeftToRight, new Typeface(textBox.FontFamily, textBox.FontStyle, textBox.FontWeight, textBox.FontStretch),
                        textBox.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(textBox).PixelsPerDip).WidthIncludingTrailingWhitespace;
                    Assert.True(textBox.ActualWidth >= textWidth + textBox.Padding.Left + textBox.Padding.Right,
                        $"{width}px: 日期 {textBox.Text} 应完整显示，文本宽{textWidth:0.0}，输入框宽{textBox.ActualWidth:0.0}");
                }
                Assert.Equal(16, module.Entries.Count);
                var grid = FindVisualChildren<DataGrid>(view).Single(item => item.IsVisible);
                grid.ScrollIntoView(grid.Items[0]);
                DoEvents();
                SavePreview(window, $"Received-long-list-{width:0}");
                grid.ScrollIntoView(grid.Items[^1]);
                DoEvents();
                Assert.NotNull(grid.ItemContainerGenerator.ContainerFromItem(grid.Items[^1]));
                module.SetViewCommand.Execute("Summary");
                DoEvents();
                Assert.True(IsVisibleText(view, module.SummaryDescription));
                SavePreview(window, $"Received-long-summary-{width:0}");
            }
            module.Keyword = "不存在的条件关键字";
            DoEvents();
            Assert.Empty(module.Entries);
            Assert.True(IsVisibleText(view, "没有匹配的条件"));
            Assert.False(module.ExportCommand.CanExecute(null));
            SavePreview(window, "Received-filter-empty");
            var action = FindButtons(view).Last(button => button.IsVisible && ReferenceEquals(button.Command, module.EmptyStateActionCommand)
                && Equals(button.Content, module.EmptyStateActionLabel));
            action.Command.Execute(null);
            DoEvents();
            Assert.False(module.HasActiveFilters);
            Assert.NotEmpty(module.Entries);
            module.SelectedProject = project;
            module.IssuedStartDate = DateTime.Today.AddDays(-1);
            module.IssuedEndDate = DateTime.Today;
        }
        _previewPrefix = string.Empty;
        theme.SetTheme(AppTheme.Light, persist: false);
    }

    private sealed class RecordingConditionDialogs : IDialogService
    {
        public bool ShowDrawingRecordEditor(DrawingRecordEditorViewModel editor) => false;
        public List<DesignConditionEditorViewModel> Editors { get; } = [];
        public DesignConditionEditorAction ShowDesignConditionEditor(DesignConditionEditorViewModel editor, DesignConditionAttachmentStorageService storage)
        {
            Editors.Add(editor);
            return DesignConditionEditorAction.None;
        }
        public bool Confirm(string title, string message, string confirmText) => throw new NotSupportedException();
        public ArchiveSectionDialogResult? PickArchiveSection(IEnumerable<ArchiveSection> sections, ArchiveSection defaultSection) => throw new NotSupportedException();
        public ArchiveSectionDialogResult? PickExistingArchiveSection(IEnumerable<ArchiveSection> sections, ArchiveSection? selectedSection) => throw new NotSupportedException();
        public WorkHourEntryDialogResult? EditWorkHourEntry(WorkHourEntry? entry, DateTime defaultDate, IReadOnlyList<string> disciplines, IReadOnlyList<string> workActivities, bool startInEditMode = false) => throw new NotSupportedException();
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in FindVisualChildren<T>(VisualTreeHelper.GetChild(root, index))) yield return child;
    }

    private static bool ContainsText(Button button, string text)
    {
        return FindElementsByText(button, text).Count > 0;
    }

    private static List<Button> FindButtons(DependencyObject root)
    {
        var results = new List<Button>();

        if (root is Button button)
        {
            results.Add(button);
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            results.AddRange(FindButtons(VisualTreeHelper.GetChild(root, i)));
        }

        return results;
    }

    private static List<TextBox> FindTextBoxes(DependencyObject root)
    {
        var results = new List<TextBox>();

        if (root is TextBox textBox)
        {
            results.Add(textBox);
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            results.AddRange(FindTextBoxes(VisualTreeHelper.GetChild(root, i)));
        }

        return results;
    }

    private static bool IsVisibleText(DependencyObject root, string text)
    {
        return FindElementsByText(root, text).Any(element =>
            element is TextBlock { IsVisible: true }
            || element is ButtonBase { IsVisible: true });
    }

    private static List<DependencyObject> FindElementsByText(DependencyObject root, string text)
    {
        var results = new List<DependencyObject>();

        if (root is TextBlock textBlock && textBlock.Text == text)
        {
            results.Add(textBlock);
        }

        if (root is ButtonBase buttonBase && buttonBase.Content is string content && content == text)
        {
            results.Add(buttonBase);
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            results.AddRange(FindElementsByText(VisualTreeHelper.GetChild(root, i), text));
        }

        return results;
    }

    private static T? FindVisualChild<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
            {
                return typed;
            }

            var found = FindVisualChild<T>(child);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static void WaitUntil(Func<bool> condition, int timeoutMilliseconds = 5000)
    {
        var deadline = Environment.TickCount + timeoutMilliseconds;

        while (!condition())
        {
            DoEvents();
            Thread.Sleep(10);

            if (Environment.TickCount > deadline)
            {
                throw new TimeoutException($"等待条件超时（{timeoutMilliseconds} ms）");
            }
        }
    }

    private static void WaitForTask(Task task, int timeoutMilliseconds = 10000)
    {
        WaitUntil(() => task.IsCompleted, timeoutMilliseconds);
        task.GetAwaiter().GetResult();
    }

    private static T WaitForTask<T>(Task<T> task, int timeoutMilliseconds = 10000)
    {
        WaitUntil(() => task.IsCompleted, timeoutMilliseconds);
        return task.GetAwaiter().GetResult();
    }

    private static void DoEvents()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Background,
            () => frame.Continue = false);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }
}
