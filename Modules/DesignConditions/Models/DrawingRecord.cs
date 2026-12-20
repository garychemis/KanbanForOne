namespace KanbanForOne.Modules.DesignConditions.Models;

public sealed record DrawingRecord
{
    public static IReadOnlyList<string> Responsibilities { get; } = ["设计", "校核", "审核", "审定"];

    public Guid Id { get; init; } = Guid.NewGuid();
    public string ProjectNumber { get; init; } = string.Empty;
    public string Discipline { get; init; } = string.Empty;
    public string Responsibility { get; init; } = string.Empty;
    public IReadOnlyList<DesignConditionDrawingSpec> DrawingSpecifications { get; init; } = [];
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    public DateTime UpdatedAt { get; init; } = DateTime.Now;

    public int DrawingCount => DrawingSpecifications.Sum(item => item.DrawingCount);
    public decimal FoldedA1 => DesignConditionDrawingSizeCatalog.TryCalculate(DrawingSpecifications, out var folded, out var error)
        ? folded
        : throw new InvalidOperationException(error);
    public string DrawingSummary => DesignConditionDrawingCodec.GetSummary(DrawingSpecifications);

    public bool TryValidate(out DesignConditionDrawingStorage storage, out string error)
    {
        storage = new DesignConditionDrawingStorage(string.Empty, string.Empty, 0);
        if (string.IsNullOrWhiteSpace(ProjectNumber)) error = "请输入项目号。";
        else if (string.IsNullOrWhiteSpace(Discipline)) error = "请输入专业。";
        else if (!Responsibilities.Contains(Responsibility)) error = "请选择设计、校核、审核或审定。";
        else return DesignConditionDrawingCodec.TrySerialize(DrawingSpecifications, out storage, out error)
            && DesignConditionDrawingSizeCatalog.TryCalculate(DrawingSpecifications, out _, out error);
        return false;
    }
}
