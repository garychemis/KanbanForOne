using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Xml.Linq;
using KanbanForOne.Services;

namespace KanbanForOne.Tests;

public sealed class ThemePreferenceStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "KanbanThemeTests", Guid.NewGuid().ToString("N"));
    private string PreferencePath => Path.Combine(_directory, "ui-settings.json");

    [Fact]
    public void New_installation_uses_light_theme()
    {
        var store = new ThemePreferenceStore(PreferencePath);
        Assert.Equal(AppTheme.Light, store.Load());
        Assert.Equal((AppTheme.Light, ColorScheme.Workflow), store.LoadAppearance());
        Assert.False(File.Exists(PreferencePath));
    }

    [Theory]
    [InlineData("{broken json")]
    [InlineData("{\"theme\":\"Unknown\"}")]
    [InlineData("{\"theme\":42}")]
    [InlineData("null")]
    [InlineData("[]")]
    public void Invalid_preferences_fall_back_to_light(string json)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(PreferencePath, json);
        Assert.Equal((AppTheme.Light, ColorScheme.Workflow), new ThemePreferenceStore(PreferencePath).LoadAppearance());
    }

    [Theory]
    [InlineData("{\"theme\":\"Dark\"}", AppTheme.Dark, ColorScheme.Workflow)]
    [InlineData("{\"theme\":\"Dark\",\"scheme\":\"Unknown\"}", AppTheme.Dark, ColorScheme.Workflow)]
    [InlineData("{\"theme\":\"Dark\",\"scheme\":1}", AppTheme.Dark, ColorScheme.Workflow)]
    [InlineData("{\"theme\":\"Dark\",\"scheme\":\"1\"}", AppTheme.Dark, ColorScheme.Workflow)]
    [InlineData("{\"theme\":\"Dark\",\"scheme\":\"Sky, Lilac\"}", AppTheme.Dark, ColorScheme.Workflow)]
    [InlineData("{\"theme\":\"Unknown\",\"scheme\":\"Lilac\"}", AppTheme.Light, ColorScheme.Lilac)]
    [InlineData("{\"scheme\":\"Navy\"}", AppTheme.Light, ColorScheme.Navy)]
    public void Legacy_or_invalid_settings_keep_the_other_valid_preference(string json, AppTheme theme, ColorScheme scheme)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(PreferencePath, json);
        var service = new ThemeService(new ThemePreferenceStore(PreferencePath));
        Assert.Equal((theme, scheme), (service.CurrentTheme, service.CurrentScheme));
        Assert.Equal(json, File.ReadAllText(PreferencePath));
    }

    public static TheoryData<AppTheme, ColorScheme> Appearances()
    {
        var cases = new TheoryData<AppTheme, ColorScheme>();
        foreach (var theme in Enum.GetValues<AppTheme>())
        foreach (var scheme in Enum.GetValues<ColorScheme>())
            cases.Add(theme, scheme);
        return cases;
    }

    [Theory]
    [MemberData(nameof(Appearances))]
    public void Scheme_and_mode_survive_switching_and_restarting_independently(AppTheme theme, ColorScheme scheme)
    {
        var store = new ThemePreferenceStore(PreferencePath);
        var service = new ThemeService(store);
        service.SetTheme(theme, persist: false);
        service.SetScheme(scheme == ColorScheme.Workflow ? ColorScheme.Sky : ColorScheme.Workflow, persist: false);
        Assert.False(File.Exists(PreferencePath));

        service.CurrentScheme = scheme;
        var restarted = new ThemeService(new ThemePreferenceStore(PreferencePath));
        Assert.Equal((theme, scheme), (restarted.CurrentTheme, restarted.CurrentScheme));
        restarted.ToggleThemeCommand.Execute(null);
        var opposite = theme == AppTheme.Light ? AppTheme.Dark : AppTheme.Light;
        Assert.Equal((opposite, scheme), (restarted.CurrentTheme, restarted.CurrentScheme));
        Assert.Equal((opposite, scheme), store.LoadAppearance());

        // 调用旧版只保存亮暗模式的接口也不能重置配色。
        store.Save(theme);
        Assert.Equal((theme, scheme), store.LoadAppearance());
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void Invalid_runtime_values_do_not_replace_the_previous_selection()
    {
        var store = new ThemePreferenceStore(PreferencePath);
        store.Save(AppTheme.Dark, ColorScheme.Teal);
        var service = new ThemeService(store);
        Assert.Throws<ArgumentOutOfRangeException>(() => service.SetScheme((ColorScheme)999));
        Assert.Throws<ArgumentOutOfRangeException>(() => service.SetTheme((AppTheme)999));
        Assert.Equal((AppTheme.Dark, ColorScheme.Teal), (service.CurrentTheme, service.CurrentScheme));
        Assert.Equal((AppTheme.Dark, ColorScheme.Teal), store.LoadAppearance());
    }

    [Fact]
    public void Last_selected_theme_survives_restarting_the_service()
    {
        var service = new ThemeService(new ThemePreferenceStore(PreferencePath));
        service.UseDarkThemeCommand.Execute(null);
        var restarted = new ThemeService(new ThemePreferenceStore(PreferencePath));
        Assert.True(restarted.IsDarkTheme);
        restarted.ToggleThemeCommand.Execute(null);
        Assert.Equal(AppTheme.Light, new ThemePreferenceStore(PreferencePath).Load());
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void Unwritable_preferences_do_not_prevent_the_current_theme_switch()
    {
        Directory.CreateDirectory(PreferencePath);
        var service = new ThemeService(new ThemePreferenceStore(PreferencePath));
        service.UseDarkThemeCommand.Execute(null);
        service.CurrentScheme = ColorScheme.Mint;
        Assert.True(service.IsDarkTheme);
        Assert.Equal(ColorScheme.Mint, service.CurrentScheme);
        Assert.Contains("无法保存", service.PreferenceMessage);
    }

    [Fact]
    public void Every_scheme_has_a_distinct_option_and_both_palettes_share_resource_keys()
    {
        var options = ThemePalettes.Options;
        Assert.Equal(Enum.GetValues<ColorScheme>(), options.Select(option => option.Id).Order());
        Assert.Distinct(options.Select(option => option.Name));
        Assert.All(options, option =>
        {
            foreach (var preview in new[] { option.Light, option.Dark })
            {
                Assert.Equal(5, preview.Swatches.Length);
                Assert.All(preview.Swatches, swatch => Assert.Matches("^#[A-Fa-f0-9]{6}$", swatch));
            }
        });
        Assert.Equal(ReadPalette(AppTheme.Light).Keys.Order(), ReadPalette(AppTheme.Dark).Keys.Order());
    }

    [Theory]
    [MemberData(nameof(Appearances))]
    public void All_schemes_keep_the_default_workflow_colors(AppTheme theme, ColorScheme scheme)
    {
        var palette = ReadPalette(theme);
        Assert.DoesNotContain(ThemePalettes.Overrides(scheme, theme).Keys, key =>
            key.StartsWith("Task", StringComparison.Ordinal) ||
            key.StartsWith("BlockedCard", StringComparison.Ordinal) ||
            key.StartsWith("Segment", StringComparison.Ordinal) ||
            key == "PriorityMediumBrush");
        var option = ThemePalettes.Options.Single(option => option.Id == ColorScheme.Workflow);
        var swatches = (theme == AppTheme.Dark ? option.Dark : option.Light).Swatches;
        string[] phases = ["Todo", "Doing", "Blocked", "Done"];
        for (var i = 0; i < phases.Length; i++)
        {
            var phase = phases[i];
            var face = phase == "Blocked" ? "BlockedCard" : $"Task{phase}";
            var segment = phase == "Blocked" ? "BlockedCard" : $"Segment{phase}";
            var label = phase == "Blocked" ? "Text" : "Foreground";
            foreach (var type in new[] { "Brush", "Color" })
            {
                Assert.Equal(palette[face + "BackgroundBrush"], palette[segment + "Background" + type]);
                Assert.Equal(palette[$"Task{phase}BorderBrush"], palette[segment + "Border" + type]);
                Assert.Equal(palette[face + "AccentBrush"], palette[segment + label + type]);
            }
            Assert.Equal((Color)ColorConverter.ConvertFromString(swatches[i]), palette[face + "BackgroundBrush"]);
        }
    }

    [Theory]
    [MemberData(nameof(Appearances))]
    public void Settings_previews_match_rendered_scheme_colors(AppTheme theme, ColorScheme scheme)
    {
        var palette = ReadPalette(theme);
        foreach (var (key, color) in ThemePalettes.Overrides(scheme, theme))
            palette[key] = color;
        var option = ThemePalettes.Options.Single(item => item.Id == scheme);
        var preview = theme == AppTheme.Dark ? option.Dark : option.Light;
        void Matches(string key, string hex) =>
            Assert.Equal(palette[key], (Color)ColorConverter.ConvertFromString(hex));
        Matches("TopNavBackgroundBrush", preview.Header);
        Matches("MainContentBackgroundBrush", preview.Canvas);
        Matches("SurfaceBrush", preview.Paper);
        Matches("TopNavSelectedBrush", preview.TabSurface);
        Matches("ActiveLineBrush", preview.TabIcon);
        Matches("PrimaryButtonBrush", preview.Action);
        Matches("NoteCardBackgroundBrush", preview.Swatches[4]);
        if (scheme != ColorScheme.Workflow)
        {
            Matches("TopNavBackgroundBrush", preview.Swatches[0]);
            Matches("AccentBrush", preview.Swatches[1]);
            Matches("ActiveLineBrush", preview.Swatches[2]);
            Matches("PrimaryButtonBrush", preview.Swatches[3]);
        }
    }

    [Theory]
    [MemberData(nameof(Appearances))]
    public void Window_surfaces_stay_distinct_from_a_white_desktop(AppTheme theme, ColorScheme scheme)
    {
        var palette = ReadPalette(theme);
        foreach (var (key, color) in ThemePalettes.Overrides(scheme, theme))
            palette[key] = color;

        // A near-white fill such as #FAFBFC is technically non-white but loses its edge.
        string[] surfaces =
        [
            "NativeWindowColor", "AppBackgroundBrush", "MainContentBackgroundBrush", "ColumnBackgroundBrush",
            "TopNavBackgroundBrush", "ToolbarBackgroundBrush", "ArchiveModuleTintBrush", "ArchiveColumnBackgroundBrush",
            "DialogSurfaceBrush", "DialogHeaderBrush", "DrawerPanelBackgroundBrush", "SpotlightSurfaceDialogBrush",
            "ConditionDialogSurfaceBrush", "ReceivedConditionDialogSurfaceBrush", "WorkHourDialogSurfaceBrush"
        ];
        foreach (var key in surfaces)
        {
            var ratio = 1.05 / (Luminance(palette[key]) + 0.05);
            Assert.True(ratio >= 1.10, $"{scheme}/{theme} {key} against white = {ratio:F3}:1");
        }
        Assert.True(1.05 / (Luminance(palette["WindowOutlineBrush"]) + 0.05) >= 1.5);
        Assert.NotEqual(palette["AppBackgroundBrush"], palette["WindowOutlineBrush"]);
    }

    [Theory]
    [MemberData(nameof(Appearances))]
    public void Palette_overrides_target_existing_colors_and_preserve_text_contrast(AppTheme theme, ColorScheme scheme)
    {
        var palette = ReadPalette(theme);
        var overrides = ThemePalettes.Overrides(scheme, theme);
        if (scheme == ColorScheme.Workflow) Assert.Empty(overrides);
        else Assert.NotEmpty(overrides);
        foreach (var (key, color) in overrides)
        {
            Assert.Contains(key, palette.Keys);
            palette[key] = color;
        }

        void Check(string foreground, string background, double minimum = 4.5)
        {
            var a = Luminance(palette[foreground]);
            var b = Luminance(palette[background]);
            var ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
            Assert.True(ratio >= minimum, $"{scheme}/{theme} {foreground} on {background} = {ratio:F2}:1");
        }
        Check("TextPrimaryBrush", "SurfaceBrush");
        Check("TextSecondaryBrush", "SurfaceBrush");
        Check("TextSecondaryBrush", "MainContentBackgroundBrush");
        Check("TextSecondaryBrush", "ToolbarBackgroundBrush");
        Check("TextPrimaryBrush", "DialogHeaderBrush");
        Check("TextSecondaryBrush", "DialogSurfaceBrush");
        Check("WorkHourSecondaryTextBrush", "WorkHourDialogSurfaceBrush");
        Check("ConditionSecondaryTextBrush", "ConditionDialogSurfaceBrush");
        Check("ReceivedConditionSecondaryTextBrush", "ReceivedConditionDialogSurfaceBrush");
        Check("AccentBrush", "FilterSelectedBrush");
        Check("TopNavTextBrush", "TopNavBackgroundBrush");
        Check("TopNavActiveBrush", "TopNavBackgroundBrush");
        Check("TopNavTextBrush", "TopNavHoverBrush");
        Check("TopNavActiveBrush", "TopNavHoverBrush");
        Check("TopNavActiveBrush", "TopNavSelectedBrush");
        Check("ActiveLineBrush", "TopNavSelectedBrush", 3);
        Check("ActiveLineBrush", "TopNavBackgroundBrush", 3);
        Assert.NotEqual(palette["TopNavBackgroundBrush"], palette["TopNavSelectedBrush"]);
        Assert.NotEqual(palette["TopNavHoverBrush"], palette["TopNavSelectedBrush"]);
        Check("TextPrimaryBrush", "SpotlightActionHoverBrush");
        Check("TextSecondaryBrush", "SpotlightActionHoverBrush");
        Check("TextPrimaryBrush", "SpotlightActionPressedBrush");
        Check("TextSecondaryBrush", "SpotlightActionPressedBrush");
        Check("SettingsHintTextBrush", "SettingsHintSurfaceBrush");
        Check("MarkdownLinkBrush", "EditorSurfaceBrush");
        Check("ArchiveModuleTextBrush", "ArchiveModuleTintBrush");
        foreach (var prefix in new[] { "", "Received" })
        {
            Check(prefix + "ConditionButtonForegroundBrush", prefix + "ConditionButtonBrush");
            Check(prefix + "ConditionButtonForegroundBrush", prefix + "ConditionButtonPressedBrush");
            Check(prefix + "DesignConditionModuleTextBrush", prefix + "DesignConditionModuleTintBrush");
            Check(prefix + "DesignConditionModuleTextBrush", prefix + "DesignConditionModuleHoverBrush");
        }
        Check("OnAccentBrush", "PrimaryButtonBrush");
        Check("OnAccentBrush", "ButtonHoverBrush");
        Check("OnAccentBrush", "ButtonPressedBrush");
        Check("OnAccentBrush", "WorkHourButtonBrush");
        Check("OnWarmAccentBrush", "WorkHourButtonPressedBrush");
        Check("AccentBrush", "SelectedBackgroundBrush");
        Check("DangerBrush", "BlockedCardBackgroundBrush");
        foreach (var role in new[] { "ReviewCheck", "ReviewAudit" })
        {
            Check(role + "InkBrush", role + "BadgeBrush");
            Check(role + "InkBrush", "ColumnBackgroundBrush");
            Check("TextPrimaryBrush", role + "SurfaceBrush");
            Check("TextSecondaryBrush", role + "SurfaceBrush");
        }
        Assert.NotEqual(palette["ReviewCheckSurfaceBrush"], palette["ReviewAuditSurfaceBrush"]);
        foreach (var phase in new[] { "TaskTodo", "TaskDoing", "BlockedCard", "TaskDone" })
        {
            Check(phase + "AccentBrush", phase + "BackgroundBrush");
            Check("TaskCardPrimaryBrush", phase + "BackgroundBrush");
            Check("TaskCardSecondaryBrush", phase + "BackgroundBrush");
        }
        Check("TaskTodoTitleBrush", "TaskTodoBackgroundBrush");
        Check("TaskDoingTitleBrush", "TaskDoingBackgroundBrush");
        Check("TaskBlockedTitleBrush", "BlockedCardBackgroundBrush");
        Check("TaskDoneTitleBrush", "TaskDoneBackgroundBrush");
        Check("TaskTodoAccentBrush", "TaskTodoTagBackgroundBrush");
        Check("TaskDoingAccentBrush", "TaskDoingTagBackgroundBrush");
        Check("BlockedCardTextBrush", "TaskBlockedTagBackgroundBrush");
        Check("DangerBrush", "TaskLateWash");
        Check("TaskCardPrimaryBrush", "TaskTodoTabBrush");
        Check("TaskCardPrimaryBrush", "TaskDoingTabBrush");
        Check("TaskCardPrimaryBrush", "TaskBlockedTabBrush");
        Check("NoteCardTextPrimaryBrush", "NoteCardBackgroundBrush");
        var papers = KanbanForOne.Converters.NoteColorBrushConverter.Choices;
        Assert.Equal(10, papers.Count);
        Assert.Distinct(papers.Select(option => option.Color));
        Assert.Distinct(papers.Select(option => option.Name));
        string PaperKey(Models.NoteColor color, string? role) => Converters.NoteColorBrushConverter.Key(color, role);
        Assert.Distinct(papers.Select(option => palette[PaperKey(option.Color, null)]));
        foreach (var option in papers)
        {
            Check(PaperKey(option.Color, "Title"), PaperKey(option.Color, null));
            Check(PaperKey(option.Color, "Ink"), PaperKey(option.Color, null));
        }
    }

    // 按 XML 读取基础色值，不创建 WPF Application 或加载控件。
    private static Dictionary<string, Color> ReadPalette(AppTheme theme, [CallerFilePath] string source = "")
    {
        var path = Path.Combine(Path.GetDirectoryName(source)!, "..", "Styles", $"{theme}Palette.xaml");
        XName key = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
        return XDocument.Load(path).Root!.Elements().ToDictionary(
            element => element.Attribute(key)!.Value,
            element => (Color)ColorConverter.ConvertFromString(element.Attribute("Color")?.Value ?? element.Value));
    }

    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255d;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        Assert.Equal(byte.MaxValue, color.A);
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
