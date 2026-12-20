namespace KanbanForOne.Services;

internal static class ProjectNumberComparer
{
    public static IComparer<string> Instance { get; } = Comparer<string>.Create(CompareProjectNumbers);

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
