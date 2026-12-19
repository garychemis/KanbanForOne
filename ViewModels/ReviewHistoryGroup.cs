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
    private static readonly IComparer<string> ProjectOrder = Comparer<string>.Create(CompareProjectNumbers);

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
            .OrderByDescending(group => group.Key, ProjectOrder)
            .Select(group => new ReviewProjectGroup(group)).ToArray();

    // 数字段按有效位数和字面值比较，无须转换为有长度限制的整数。
    private static int CompareProjectNumbers(string x, string y)
    {
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var left = ReadNumber(x, ref i);
                var right = ReadNumber(y, ref j);
                var length = left.Length.CompareTo(right.Length);
                if (length != 0) return length;
                var number = left.SequenceCompareTo(right);
                if (number != 0) return number;
            }
            else
            {
                var order = x[i++].CompareTo(y[j++]);
                if (order != 0) return order;
            }
        }

        // 数值相同时保留前导零不同的独立项目，并使顺序稳定。
        var remaining = (x.Length - i).CompareTo(y.Length - j);
        return remaining != 0 ? remaining : string.CompareOrdinal(x, y);

        static ReadOnlySpan<char> ReadNumber(string value, ref int index)
        {
            var start = index;
            while (index < value.Length && char.IsAsciiDigit(value[index])) index++;
            return value.AsSpan(start, index - start).TrimStart('0');
        }
    }
}
