namespace KanbanForOne.Modules.DesignConditions.Models;

/// <summary>一项图纸明细。同一项目的多项图纸可以使用相同图幅。</summary>
public sealed record DrawingRecordLine(
    string DrawingSize,
    int DrawingCount,
    string DrawingName = "",
    DateTime? SignedDate = null,
    DateTime? IssueDate = null)
{
    public decimal FoldedA1 => DesignConditionDrawingSizeCatalog.TryGetDefinition(DrawingSize, out var size)
        ? DrawingCount * size.FoldedA1Factor
        : throw new InvalidOperationException($"图幅“{DrawingSize}”无法计算折 A1。");
}

public sealed record DrawingRecord
{
    public static IReadOnlyList<string> Responsibilities { get; } = ["设计", "校核", "审核", "审定"];

    public Guid Id { get; init; } = Guid.NewGuid();
    public int Year { get; init; } = DateTime.Today.Year;
    public string ProjectNumber { get; init; } = string.Empty;
    public string Discipline { get; init; } = string.Empty;
    public string Responsibility { get; init; } = string.Empty;
    public IReadOnlyList<DrawingRecordLine> DrawingSpecifications { get; init; } = [];
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    public DateTime UpdatedAt { get; init; } = DateTime.Now;

    public int DrawingCount => DrawingSpecifications.Sum(item => item.DrawingCount);
    public decimal FoldedA1 => DrawingSpecifications.Sum(item => item.FoldedA1);
    public string DrawingNames => string.Join("、", DrawingSpecifications
        .Select(line => line.DrawingName).Where(name => !string.IsNullOrWhiteSpace(name)));
    public string DrawingSummary => string.Join(" · ", DrawingSpecifications
        .GroupBy(item => item.DrawingSize.Trim(), StringComparer.OrdinalIgnoreCase)
        .Select(group => $"{group.Key} × {group.Sum(item => item.DrawingCount)}"));

    public bool TryValidate(out string error)
    {
        if (Year is < 1 or > 9999) error = "请输入 1 至 9999 之间的年份。";
        else if (string.IsNullOrWhiteSpace(ProjectNumber)) error = "请输入项目号。";
        else if (string.IsNullOrWhiteSpace(Discipline)) error = "请输入专业。";
        else if (!Responsibilities.Contains(Responsibility)) error = "请选择设计、校核、审核或审定。";
        else if (DrawingSpecifications.Count == 0) error = "请至少添加一项图纸。";
        else
        {
            long total = 0;
            for (var i = 0; i < DrawingSpecifications.Count; i++)
            {
                var line = DrawingSpecifications[i];
                if (!DesignConditionDrawingSizeCatalog.TryGetDefinition(line.DrawingSize, out _))
                {
                    error = $"第 {i + 1} 行：请选择固定图幅。";
                    return false;
                }
                if (line.DrawingCount <= 0)
                {
                    error = $"第 {i + 1} 行：数量必须是大于 0 的整数。";
                    return false;
                }
                total += line.DrawingCount;
            }
            if (total > int.MaxValue)
            {
                error = "图纸总张数超过允许范围。";
                return false;
            }
            error = string.Empty;
            return true;
        }
        return false;
    }
}
