namespace KanbanForOne.Models;

public sealed record ReviewOpinion(
    Guid Id,
    string ProjectNumber,
    string Discipline,
    string Role,
    string Content,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    string DesignFileName = "")
{
    public DateTime ReviewDate { get; init; } = CreatedAt.Date;

    internal static string NormalizeDesignFileName(string? value) =>
        (value ?? string.Empty).ReplaceLineEndings(" ").Trim();

    public string Preview
    {
        get
        {
            // 历史卡片只展示前两行，避免为长篇意见排版全文。
            var limit = Math.Min(Content.Length, 160);
            if (limit < Content.Length && char.IsHighSurrogate(Content[limit - 1])) limit--;
            var preview = Content[..limit].ReplaceLineEndings("\n");
            var first = preview.IndexOf('\n');
            var second = first < 0 ? -1 : preview.IndexOf('\n', first + 1);
            if (second >= 0) return preview[..second] + "…";
            return limit < Content.Length ? preview + "…" : preview;
        }
    }
}
