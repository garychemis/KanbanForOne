using System.Windows;
using System.Windows.Controls;

namespace KanbanForOne.Controls;

/// <summary>Keep tags and scheduling details together until they need separate lines.</summary>
internal sealed class TaskMetadataPanel : Panel
{
    private const double ColumnGap = 12;
    private const double RowGap = 8;
    private bool _stacked;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 2) return base.MeasureOverride(availableSize);
        InternalChildren[0].Measure(availableSize);
        InternalChildren[1].Measure(availableSize);

        var tags = InternalChildren[0].DesiredSize;
        var details = InternalChildren[1].DesiredSize;
        var gap = tags.Width > 0 && details.Width > 0 ? ColumnGap : 0;
        var width = tags.Width + gap + details.Width;
        // Arrange may receive a pixel-rounded width. Keep the row count we measured.
        _stacked = gap > 0 && width > availableSize.Width;
        return _stacked
            ? new Size(Math.Max(tags.Width, details.Width), tags.Height + RowGap + details.Height)
            : new Size(width, Math.Max(tags.Height, details.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count != 2) return base.ArrangeOverride(finalSize);
        var tags = InternalChildren[0].DesiredSize;
        var details = InternalChildren[1].DesiredSize;
        var top = _stacked ? tags.Height + RowGap : 0;
        var left = _stacked || tags.Width == 0 ? 0 : Math.Max(0, finalSize.Width - details.Width);
        InternalChildren[0].Arrange(new Rect(0, 0, tags.Width, _stacked ? tags.Height : finalSize.Height));
        InternalChildren[1].Arrange(new Rect(left, top, finalSize.Width - left, Math.Max(0, finalSize.Height - top)));
        return finalSize;
    }
}
