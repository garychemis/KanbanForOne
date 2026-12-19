using System.Windows.Media;

namespace KanbanForOne.Services;

public enum ColorScheme { Workflow, Sky, Lilac, Mint, Teal, Navy }

public sealed record PaletteOption(ColorScheme Id, string Name, string[] Swatches);

/// <summary>
/// Task colors belong to the light and dark palettes. Schemes customize the
/// workspace, controls and default note paper without remapping workflow states.
/// </summary>
internal static class ThemePalettes
{
    public static IReadOnlyList<PaletteOption> Options { get; } =
    [
        new(ColorScheme.Workflow, "环节配色", ["#DEE3EA", "#CCEDFF", "#FFDFE7", "#C6F5DB", "#FFECA3"]),
        new(ColorScheme.Sky, "晴空杏桃", ["#EAF2FB", "#78A8EE", "#FFD6B1", "#CCA8DE", "#FFF3DF"]),
        new(ColorScheme.Lilac, "紫藤柠檬", ["#F1EDF9", "#A28ADA", "#FFE59A", "#ECB6A8", "#FFF6DB"]),
        new(ColorScheme.Mint, "薄荷晨雾", ["#E8F3F1", "#55AA97", "#B2E8DA", "#C1ABD9", "#FEF8E6"]),
        new(ColorScheme.Teal, "初版青绿", ["#EAF1F2", "#12685E", "#86CEC0", "#E3AF9E", "#FFF7D8"]),
        new(ColorScheme.Navy, "深蓝", ["#182C46", "#2456A6", "#96C6FF", "#E3B088", "#FBF6E7"])
    ];

    // One pair per scheme. The foreground is always defined together with the button fill.
    private sealed record Colors(
        string Canvas, string Paper, string Ink, string Muted, string Border,
        string Accent, string Selected, string Header, string Underline,
        string Action, string ActionText, string ActionHover, string Pressed,
        string Note, string NoteText);

    private static Colors GetColors(ColorScheme scheme, bool dark) => (scheme, dark) switch
    {
        (ColorScheme.Sky, false) => new(
            "EAF2FB","FFFEFC","354563","596880","D9E4F2", "365E9D","E2EFFF","DFEBF8","78A8EE",
            "FFD6B1","6C3B23","FFC79E","F8B888", "FFF3DF","77502C"),
        (ColorScheme.Sky, true) => new(
            "202633","2B3446","E5EBF7","BCC8DE","434F67", "A8C9FA","384B68","273044","96BFFF",
            "F6C79D","503021","FFDCB9","E9AF7E", "40362F","F6D8B7"),
        (ColorScheme.Lilac, false) => new(
            "F1EDF9","FFFEFD","453E59","645E78","E4DFF0", "694C94","EDE5FC","EAE4F5","A28ADA",
            "FFE59A","654619","FFDB78","F8CE68", "FFF6DB","69501F"),
        (ColorScheme.Lilac, true) => new(
            "262332","333044","EEE9F8","CBC2DC","514962", "D1BBFC","4A4065","302B40","BDA5F3",
            "F5D684","583D13","FFEAAB","EEC468", "40392F","F2DCAC"),
        (ColorScheme.Mint, false) => new(
            "E8F3F1","FDFEFC","294644","506764","D9E6E2", "176D67","D9F1EA","DDEDEA","55AA97",
            "B2E8DA","145349","A7E0CD","94D5C0", "FEF8E6","625632"),
        (ColorScheme.Mint, true) => new(
            "1D2629","293438","E1ECE8","B5C7C4","405053", "99DACA","354C4B","253033","87C9B9",
            "A8DCCC","183E38","BFE7DA","94CDBC", "393831","E5D8B5"),
        (ColorScheme.Teal, false) => new(
            "EAF1F2","FFFFFF","172F39","536770","D6DFE2", "12685E","E2F0EC","E1EBED","12685E",
            "12685E","FFFFFF","0F5C54","0C4F48", "FFF7D8","594715"),
        (ColorScheme.Teal, true) => new(
            "181A1F","292D34","E9E7E2","B1B5BE","414853", "86CEC0","334341","252B2F","86CEC0",
            "86CEC0","132E2A","A2DACF","72BAAC", "37332A","F4DFA3"),
        (ColorScheme.Navy, false) => new(
            "EDF1F6","FFFFFF","1E2C40","52627A","CFD8E4", "2456A6","EBF1FF","182C46","96C6FF",
            "2456A6","FFFFFF","1C488C","16376F", "FBF6E7","594921"),
        (ColorScheme.Navy, true) => new(
            "171C24","242C39","E7ECF4","B4C1D1","3D4B60", "9FBFFF","303F59","111E30","9FBFFF",
            "9FBFFF","102747","B7D0FF","89ADF6", "353127","F2E2B3"),
        _ => throw new ArgumentOutOfRangeException(nameof(scheme))
    };

    private static Color Parse(string value) => (Color)ColorConverter.ConvertFromString("#" + value);

    // Mix in sRGB, like the interactive preview.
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
        var navy = scheme == ColorScheme.Navy;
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
        var hover = Mix(paper, accent, dark ? 0.14 : 0.06);
        // Keep the window distinct on a white desktop without tinting card stock or inputs.
        Set(canvas, "AppBackgroundBrush", "MainContentBackgroundBrush", "ColumnBackgroundBrush",
            "ArchiveColumnBackgroundBrush", "NativeWindowColor");
        Set(Mix(divider, ink, 0.16), "WindowOutlineBrush");
        Set(dark ? paper : Mix(canvas, paper, 0.18), "ToolbarBackgroundBrush");
        Set(dark ? paper : canvas, "DrawerPanelBackgroundBrush", "DialogSurfaceBrush",
            "DialogHeaderBrush", "SpotlightSurfaceDialogBrush");
        Set(canvas, "WorkHourDialogSurfaceBrush", "ConditionDialogSurfaceBrush", "ReceivedConditionDialogSurfaceBrush");
        Set(paper, "SurfaceBrush", "CardSurfaceBrush", "CardSurfaceColor", "EditorSurfaceBrush");
        Set(ink, "TextPrimaryBrush", "DrawerTextPrimaryBrush", "DrawerTextPrimaryColor", "SpotlightTextPrimaryBrush",
            "BrandNavyBrush", "BrandNavyColor", "EditorForegroundBrush", "MarkdownForegroundBrush");
        Set(muted, "TextSecondaryBrush", "DrawerTextSecondaryBrush", "SpotlightTextSecondaryBrush",
            "NativeMutedTextColor", "TagPlaceholderBrush");
        Set(divider, "BorderBrushSoft", "DrawerSoftDividerColor", "DrawerSoftDividerBrush");
        Set(accent, "AccentBrush", "BrandTealBrush", "BrandTealColor", "WorkOptionAccentBrush", "SettingsActionFocusBrush");
        Set(dark ? selected : Mix(selected, accent, 0.075), "FilterSelectedBrush");
        Set(selected, "SelectedBackgroundBrush", "BrandTealTintBrush",
            "DrawerStrongSurfaceBrush", "DrawerStrongSurfaceColor", "WorkHourSelectedBrush");
        Set(hover, "HoverBrush", "DialogSurfaceHoverBrush");
        Set(header, "TopNavBackgroundBrush");
        Set(navy ? Parse(dark ? "C1CFE3" : "D0DEEF") : ink, "TopNavTextBrush", "TopNavCloseBrush");
        Set(navy ? System.Windows.Media.Colors.White : accent, "TopNavActiveBrush");
        var navHover = dark ? hover : Mix(header, accent, 0.08);
        Set(navy ? Parse(dark ? "263956" : "294362") : navHover, "TopNavHoverBrush");
        Set(Parse(c.Underline), "ActiveLineBrush");
        Set(Parse(c.Action), "PrimaryButtonBrush", "SolidActionBrush", "WorkOptionAccentStrongBrush",
            "SpotlightPrimaryBrush", "WorkHourButtonBrush");
        Set(Parse(c.ActionText), "OnAccentBrush", "OnWarmAccentBrush");
        Set(Parse(c.ActionHover), "ButtonHoverBrush", "SpotlightActionHoverBrush", "SettingsActionHoverBrush");
        Set(Parse(c.Pressed), "ButtonPressedBrush", "SpotlightActionPressedBrush", "SettingsActionPressedBrush",
            "WorkHourButtonPressedBrush");
        var note = Parse(c.Note);
        var noteText = Parse(c.NoteText);
        Set(note, "NoteCardBackgroundBrush", "NoteCardBackgroundColor", "DrawerNoteBackgroundBrush");
        Set(noteText, "NoteCardTextPrimaryBrush", "NoteCardTextSecondaryBrush", "NoteCardHoverBorderBrush");
        Set(Mix(note, noteText, 0.2), "NoteCardBorderBrush");
        return map;
    }
}
