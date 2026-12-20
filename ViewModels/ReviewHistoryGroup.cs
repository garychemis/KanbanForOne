using KanbanForOne.Models;
using KanbanForOne.Services;

namespace KanbanForOne.ViewModels;

public abstract class ReviewHistoryGroup : ObservableObject
{
    private bool _isExpanded = true;
    internal Action<bool>? ExpansionChanged { get; set; }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value)) ExpansionChanged?.Invoke(value);
        }
    }
}

public sealed class ReviewDisciplineGroup : ReviewHistoryGroup
{
    internal ReviewDisciplineGroup(IGrouping<string, ReviewOpinion> group)
    {
        Discipline = group.Key;
        Opinions = group.ToArray();
    }

    public string Discipline { get; }
    public IReadOnlyList<ReviewOpinion> Opinions { get; }
    public int Count => Opinions.Count;
}

public sealed class ReviewProjectGroup : ReviewHistoryGroup
{
    private ReviewProjectGroup(IGrouping<string, ReviewOpinion> group)
    {
        ProjectNumber = group.Key;
        Count = group.Count();
        CheckCount = group.Count(item => item.Role == "校核");
        // 数据源已按修改时间倒序，GroupBy 保留各专业首次出现的顺序和组内顺序。
        Disciplines = group.GroupBy(item => item.Discipline.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(items => new ReviewDisciplineGroup(items)).ToArray();
    }

    public string ProjectNumber { get; }
    public int Count { get; }
    public int CheckCount { get; }
    public int AuditCount => Count - CheckCount;
    public IReadOnlyList<ReviewDisciplineGroup> Disciplines { get; }

    internal static IReadOnlyList<ReviewProjectGroup> GroupOpinions(IEnumerable<ReviewOpinion> opinions) =>
        opinions.GroupBy(item => WorkHourValueConverter.NormalizeProjectNumber(item.ProjectNumber))
            .OrderByDescending(group => group.Key, ProjectNumberComparer.Instance)
            .Select(group => new ReviewProjectGroup(group)).ToArray();
}
