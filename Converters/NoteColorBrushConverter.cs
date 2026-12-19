using System.Globalization;
using System.Windows.Data;
using KanbanForOne.Models;
using KanbanForOne.Services;

namespace KanbanForOne.Converters;

public sealed record PaperOption(NoteColor Color, string Name);

public sealed class NoteColorBrushConverter : IValueConverter
{
    public static IReadOnlyList<PaperOption> Choices { get; } =
    [
        new(NoteColor.Butter, "奶油黄"),
        new(NoteColor.Apricot, "杏子橙"),
        new(NoteColor.Coral, "珊瑚红"),
        new(NoteColor.Rose, "蔷薇粉"),
        new(NoteColor.Lilac, "雾藤紫"),
        new(NoteColor.Sky, "晴空蓝"),
        new(NoteColor.Lagoon, "浅湖青"),
        new(NoteColor.Mint, "薄荷绿"),
        new(NoteColor.Sage, "嫩芽绿"),
        new(NoteColor.Mist, "月光灰")
    ];

    internal static string Key(NoteColor color, string? role)
    {
        if (!Enum.IsDefined(color)) color = NoteColor.Butter;
        if (color == NoteColor.Butter)
            return role switch
            {
                "Ink" => "NoteCardHoverBorderBrush",
                "Edge" => "NoteCardBorderBrush",
                "Title" => "NoteCardTextPrimaryBrush",
                "Muted" => "NoteCardTextSecondaryBrush",
                _ => "NoteCardBackgroundBrush"
            };
        return role switch
        {
            "Ink" => $"Paper{color}InkBrush",
            "Edge" => $"Paper{color}EdgeBrush",
            "Title" => "TextPrimaryBrush",
            "Muted" => $"Paper{color}InkBrush",
            _ => $"Paper{color}Brush"
        };
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var color = value is NoteColor selected ? selected : NoteColor.Butter;
        return ThemeService.GetBrush(Key(color, parameter as string), "#FFF8DC");
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
