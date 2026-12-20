using System.Windows.Media;

namespace KanbanForOne.Services;

public enum ColorScheme { Workflow, Sky, Lilac, Mint, Teal, Navy }

public sealed record PalettePreview(string Header, string Canvas, string Paper, string TabSurface, string TabIcon,
    string Action, string[] Swatches);
public sealed record PaletteOption(ColorScheme Id, string Name, PalettePreview Light, PalettePreview Dark);

/// <summary>
/// Shared workflow states, review roles, warning colors and manually chosen note
/// papers stay in the XAML dictionaries. Each scheme supplies its own UI colors.
/// </summary>
internal static class ThemePalettes
{
    public static IReadOnlyList<PaletteOption> Options { get; } =
    [
        new(ColorScheme.Workflow, "环节配色",
            new("#E7EAF1", "#EEF0F5", "#FFFFFF", "#FFFFFF", "#465FCF", "#263450",
                ["#DEE3EA", "#CCEDFF", "#FFDFE7", "#C6F5DB", "#FFF3C9"]),
            new("#1D202B", "#161820", "#232632", "#353F5D", "#9BAFFF", "#D7DFFF",
                ["#2B333E", "#1F415A", "#4C303F", "#1C4235", "#413822"])),
        Option(ColorScheme.Sky, "晴空杏桃"),
        Option(ColorScheme.Lilac, "紫藤柠檬"),
        Option(ColorScheme.Mint, "薄荷晨雾"),
        Option(ColorScheme.Teal, "初版青绿"),
        Option(ColorScheme.Navy, "深蓝")
    ];

    private static PaletteOption Option(ColorScheme id, string name)
    {
        PalettePreview Preview(bool dark)
        {
            var c = GetColors(id, dark);
            return new("#" + c.Header, "#" + c.Canvas, "#" + c.Paper,
                TabSurface(id, c, dark).ToString(), "#" + c.TabIcon, "#" + c.Action,
                ["#" + c.Header, "#" + c.Accent, "#" + c.TabIcon, "#" + c.Action, "#" + c.Note]);
        }
        return new(id, name, Preview(false), Preview(true));
    }

    private sealed record Colors(
        string Canvas, string Paper, string Ink, string Muted, string Border,
        string Accent, string Selected, string Header, string TabIcon,
        string Action, string ActionText, string ActionHover, string Pressed,
        string Note, string NoteText);

    private static Colors GetColors(ColorScheme scheme, bool dark) => (scheme, dark) switch
    {
        (ColorScheme.Sky, false) => new(
            "EAF1F9", "FFFEFC", "182E49", "4A607A", "CFDDEB",
            "17559D", "D7E9FE", "D5E8FF", "2C6DCB",
            "FFAB7D", "4B2314", "FF9865", "F58856", "FFE9D7", "733E24"),
        (ColorScheme.Sky, true) => new(
            "131D2B", "202F43", "E9F2FF", "B1C3DB", "324861",
            "A6D3FF", "263F60", "1C3450", "7CBAFF",
            "FFAE84", "472011", "FFC09F", "F2976D", "473027", "FFD0B2"),
        (ColorScheme.Lilac, false) => new(
            "F1EEF8", "FFFEFF", "312546", "635778", "DED7EC",
            "6339A9", "E8DDFB", "E6DBFA", "8154C9",
            "F9D760", "49320A", "F8CB3C", "EDBA31", "FFF2B9", "674910"),
        (ColorScheme.Lilac, true) => new(
            "1E1929", "2C253C", "F5EEFF", "C4B8D9", "463A59",
            "D4B7FF", "43315E", "35274D", "BC92FF",
            "F4D569", "422C07", "FFE593", "E7C04B", "45391F", "FFE39A"),
        (ColorScheme.Mint, false) => new(
            "E9F2ED", "FEFFFC", "182F2B", "4B655D", "CDDFD6",
            "096351", "D0EDE1", "D2EEE2", "14826C",
            "79DAB9", "083D32", "60CDA8", "48BE99", "F1F4C9", "495922"),
        (ColorScheme.Mint, true) => new(
            "121F1D", "1F302C", "E6F6ED", "ADC7BD", "334C45",
            "8FE8C8", "244B40", "1C3932", "68D7AE",
            "84E0BB", "0D3529", "A1EDD0", "68CDA6", "343D25", "DEEEAC"),
        (ColorScheme.Teal, false) => new(
            "F0F1EC", "FFFEFA", "183735", "506463", "D2DCD6",
            "006557", "D3EBE3", "103F40", "75E3C0",
            "006F62", "FFFFFF", "005E54", "004F47", "FFF0D5", "65451A"),
        (ColorScheme.Teal, true) => new(
            "171D1D", "242D2D", "F0F4EC", "BAC9C4", "3A4846",
            "89E0CC", "244941", "0E3234", "63D9BF",
            "70D4C0", "082E29", "8BE2D1", "55C2AC", "413528", "F5D3A6"),
        (ColorScheme.Navy, false) => new(
            "E9EEF6", "FFFFFF", "142640", "4C607C", "D0DAE9",
            "184EAC", "DCE8FF", "11274C", "80B7FF",
            "205BD3", "FFFFFF", "194CBB", "163F99", "FFF1D7", "6B471B"),
        (ColorScheme.Navy, true) => new(
            "0E1626", "1C2940", "EAF0FF", "AFC1DC", "30415F",
            "A9C9FF", "263F64", "0B1D39", "6DA8FF",
            "8FBAFF", "0B2244", "AECFFF", "75A7F8", "3B3226", "FFD8A0"),
        _ => throw new ArgumentOutOfRangeException(nameof(scheme))
    };

    private static Color Parse(string value) => (Color)ColorConverter.ConvertFromString("#" + value);

    private static bool HasDeepHeader(ColorScheme scheme) => scheme is ColorScheme.Teal or ColorScheme.Navy;

    private static Color TabSurface(ColorScheme scheme, Colors colors, bool dark) =>
        dark || HasDeepHeader(scheme)
            ? Mix(Parse(colors.Header), Parse(colors.TabIcon), .19)
            : Parse(colors.Paper);

    private static Color Mix(Color surface, Color tone, double weight)
    {
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * weight);
        return Color.FromRgb(Channel(surface.R, tone.R), Channel(surface.G, tone.G), Channel(surface.B, tone.B));
    }

    public static IReadOnlyDictionary<string, Color> Overrides(ColorScheme scheme, AppTheme theme)
    {
        var map = new Dictionary<string, Color>();
        if (scheme == ColorScheme.Workflow) return map;
        var dark = theme == AppTheme.Dark;
        var c = GetColors(scheme, dark);
        void Set(Color color, params string[] keys)
        {
            foreach (var key in keys) map[key] = color;
        }
        var ink = Parse(c.Ink);
        var canvas = Parse(c.Canvas);
        var header = Parse(c.Header);
        var divider = Parse(c.Border);
        var selected = Parse(c.Selected);
        var paper = Parse(c.Paper);
        var accent = Parse(c.Accent);
        var muted = Parse(c.Muted);
        var hover = Mix(paper, accent, dark ? .11 : .07);
        var subtle = Mix(paper, muted, dark ? .065 : .055);
        var fieldBorder = Mix(paper, muted, dark ? .42 : .36);
        var tint = Mix(paper, accent, dark ? .08 : .045);
        var tintEdge = Mix(divider, accent, .15);
        var action = Parse(c.Action);
        var pressed = Parse(c.Pressed);
        var onAction = Parse(c.ActionText);

        // Window and paper surfaces. Native menus and editor popups use the same paper.
        Set(canvas, "AppBackgroundBrush", "MainContentBackgroundBrush", "ColumnBackgroundBrush",
            "ArchiveColumnBackgroundBrush", "NativeWindowColor", "WorkHourDialogSurfaceBrush",
            "ConditionDialogSurfaceBrush", "ReceivedConditionDialogSurfaceBrush");
        Set(Mix(divider, ink, .16), "WindowOutlineBrush");
        Set(Mix(canvas, paper, dark ? .56 : .16), "ToolbarBackgroundBrush", "ArchiveModuleTintBrush");
        Set(dark ? paper : canvas, "DrawerPanelBackgroundBrush", "DialogSurfaceBrush",
            "DialogHeaderBrush", "SpotlightSurfaceDialogBrush");
        Set(paper, "SurfaceBrush", "CardSurfaceBrush", "CardSurfaceColor", "EditorSurfaceBrush",
            "BrandPaperColor", "BrandPaperBrush", "DrawerSoftSurfaceBrush", "SpotlightSurfaceBlockBrush",
            "SpotlightSurfaceInputBrush", "WorkOptionPanelBrush", "WorkHourFieldBackgroundBrush",
            "ConditionFieldBackgroundBrush", "ReceivedConditionFieldBackgroundBrush");
        Set(paper with { A = 0xDF }, "SpotlightTranslucentSurfaceBrush");
        Set(paper with { A = 0xBF }, "SpotlightSegmentSurfaceBrush");
        Set(paper with { A = 0x99 }, "AttachmentDropSurfaceBrush");
        Set(paper with { A = 0x55 }, "ArchiveDialogBadgeBrush");
        Set(subtle, "ArchiveCardTintBrush", "WorkOptionChipBrush", "SettingsReleaseSurfaceBrush",
            "MarkdownCodeBackgroundBrush", "MarkdownInlineCodeBackgroundBrush", "TagChipBackgroundBrush",
            "DisabledBrush", "SettingsDisabledSurfaceBrush", "ColumnInactiveBrush");
        Set(ink, "TextPrimaryBrush", "DrawerTextPrimaryBrush", "DrawerTextPrimaryColor", "SpotlightTextPrimaryBrush",
            "BrandNavyBrush", "BrandNavyColor", "EditorForegroundBrush", "MarkdownForegroundBrush",
            "MarkdownCodeForegroundBrush", "MarkdownInlineCodeForegroundBrush", "SettingsChipTextBrush",
            "WorkHourPrimaryTextBrush", "ConditionPrimaryTextBrush", "ReceivedConditionPrimaryTextBrush");
        Set(muted, "TextSecondaryBrush", "DrawerTextSecondaryBrush", "SpotlightTextSecondaryBrush",
            "NativeMutedTextColor", "TagPlaceholderBrush", "TagChipForegroundBrush", "DrawerMutedBrush",
            "InputDisabledTextBrush", "SpotlightDisabledTextBrush", "SpotlightTextMutedBrush",
            "SettingsDisabledTextBrush", "SettingsMutedTextBrush", "SettingsPlaceholderBrush",
            "WorkHourSecondaryTextBrush", "WorkHourDisabledTextBrush", "ConditionSecondaryTextBrush",
            "ReceivedConditionSecondaryTextBrush", "ConditionTreeSecondaryBrush", "ReceivedConditionTreeSecondaryBrush",
            "MarkdownMutedBrush", "MarkdownQuoteForegroundBrush", "ArchiveModuleTextBrush");
        Set(divider, "BorderBrushSoft", "DrawerSoftDividerColor", "DrawerSoftDividerBrush", "SpotlightDividerBrush",
            "SpotlightBorderSoftBrush", "MarkdownDividerBrush", "MarkdownQuoteBorderBrush", "SettingsReleaseBorderBrush",
            "SettingsGroupBorderBrush", "WorkOptionChipBorderBrush", "ArchiveModuleBorderBrush");
        Set(fieldBorder, "ControlBorderBrush", "EditorBorderBrush", "TagEditorBorderBrush", "SettingsInputBorderBrush",
            "WorkHourBorderBrush", "ConditionFieldBorderBrush", "ReceivedConditionFieldBorderBrush", "ScrollThumbBrush");
        Set(Mix(paper, muted, .76), "ScrollThumbHoverBrush");

        // Keep secondary hover states legible with ordinary text, even for saturated primary buttons.
        Set(accent, "AccentBrush", "BrandTealBrush", "BrandTealColor", "WorkOptionAccentBrush", "SettingsActionFocusBrush",
            "SpotlightFocusBorderBrush", "MarkdownLinkBrush", "SettingsHintTextBrush", "SettingsGroupBadgeTextBrush");
        Set(selected, "FilterSelectedBrush", "SelectedBackgroundBrush", "BrandTealTintBrush", "DrawerStrongSurfaceBrush",
            "DrawerStrongSurfaceColor", "WorkHourSelectedBrush", "SpotlightActionPressedBrush", "SettingsGroupBadgeBrush",
            "ConditionFieldSelectedBrush", "ReceivedConditionFieldSelectedBrush");
        Set(hover, "HoverBrush", "DialogSurfaceHoverBrush", "WorkHourHoverBrush", "ArchiveModuleHoverBrush",
            "ArchiveColumnInactiveBrush", "SpotlightHoverSurfaceBrush", "SpotlightActionHoverBrush", "ConditionFieldHoverBrush",
            "ConditionRowHoverBrush", "ReceivedConditionFieldHoverBrush", "ReceivedConditionRowHoverBrush");
        Set(tint, "SettingsHintSurfaceBrush", "DesignConditionModuleTintColor", "DesignConditionModuleTintBrush",
            "IssuedDesignConditionModuleTintBrush");
        Set(tintEdge, "SettingsHintBorderBrush", "DesignConditionModuleBorderBrush");
        Set(accent, "DesignConditionModuleAccentBrush", "DesignConditionModuleAccentHoverBrush",
            "DesignConditionModuleAccentPressedBrush", "DesignConditionModuleTextBrush", "DesignConditionModuleHoverBorderBrush",
            "IssuedDesignConditionModuleTextBrush", "IssuedDesignConditionModuleAccentBrush", "ConditionInputHoverBorderBrush");
        Set(hover, "DesignConditionModuleHoverBrush", "ConditionDrawingHeaderBrush");
        Set(subtle, "ReceivedDesignConditionModuleTintBrush", "ReceivedConditionDrawingAlternateRowBrush");
        Set(muted, "ReceivedDesignConditionModuleAccentBrush", "ReceivedDesignConditionModuleAccentHoverBrush",
            "ReceivedDesignConditionModuleAccentPressedBrush", "ReceivedDesignConditionModuleTextBrush",
            "ReceivedDesignConditionModuleHoverBorderBrush", "ReceivedConditionInputHoverBorderBrush");
        Set(divider, "ReceivedDesignConditionModuleBorderBrush");
        Set(Mix(paper, muted, .12), "ReceivedDesignConditionModuleHoverBrush", "ReceivedConditionDrawingHeaderBrush");
        Set(Mix(paper, muted, .035), "ConditionDrawingAlternateRowBrush");

        var deepHeader = HasDeepHeader(scheme);
        var navText = deepHeader ? Mix(header, System.Windows.Media.Colors.White, .84) : ink;
        Set(header, "TopNavBackgroundBrush", "SideNavBackgroundBrush");
        Set(navText, "TopNavTextBrush", "TopNavCloseBrush");
        Set(deepHeader ? System.Windows.Media.Colors.White : accent, "TopNavActiveBrush");
        Set(TabSurface(scheme, c, dark), "TopNavSelectedBrush");
        Set(Mix(header, deepHeader ? navText : accent, deepHeader ? .10 : .07), "TopNavHoverBrush");
        Set(Parse(c.TabIcon), "ActiveLineBrush");
        Set(action, "PrimaryButtonBrush", "SolidActionBrush", "WorkOptionAccentStrongBrush", "SpotlightPrimaryBrush",
            "WorkHourButtonBrush", "ConditionButtonBrush", "ReceivedConditionButtonBrush");
        Set(onAction, "OnAccentBrush", "OnWarmAccentBrush", "ConditionButtonForegroundBrush", "ReceivedConditionButtonForegroundBrush");
        Set(Parse(c.ActionHover), "ButtonHoverBrush", "BrandNavyHoverColor", "SettingsActionHoverBrush");
        Set(pressed, "ButtonPressedBrush", "BrandNavyPressedColor", "SettingsActionPressedBrush",
            "WorkHourButtonPressedBrush", "ConditionButtonPressedBrush", "ReceivedConditionButtonPressedBrush");
        var note = Parse(c.Note);
        var noteText = Parse(c.NoteText);
        Set(note, "NoteCardBackgroundBrush", "NoteCardBackgroundColor", "DrawerNoteBackgroundBrush");
        Set(noteText, "NoteCardTextPrimaryBrush", "NoteCardTextSecondaryBrush", "NoteCardHoverBorderBrush");
        Set(Mix(note, noteText, 0.2), "NoteCardBorderBrush");
        return map;
    }
}
