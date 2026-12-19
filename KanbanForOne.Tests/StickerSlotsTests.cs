using System.Windows;
using KanbanForOne.Controls;

namespace KanbanForOne.Tests;

public sealed class StickerSlotsTests
{
    [Theory]
    [InlineData(251, 25, 0, 0)]   // A few pixels over the seam should not move the target.
    [InlineData(259, 25, 0, 1)]
    [InlineData(246, 25, 1, 1)]
    [InlineData(240, 25, 1, 0)]
    [InlineData(755, 281, 3, 3)]
    [InlineData(755, 284, 3, 7)]
    [InlineData(500, 642, 3, 9)]  // Unfilled cells in the final row append.
    [InlineData(-14, -10, 6, 0)]
    [InlineData(1010, 385, 8, 7)]
    [InlineData(22, 1000, 8, 9)]
    public void Pointer_tracks_the_wall_with_hysteresis_and_clamped_edges(int x, int y, int previous, int expected)
    {
        var slots = new StickerSlots(10, 4, 250, 275);
        Assert.Equal(expected, slots.HitTest(new Point(x, y), previous));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 5)]
    [InlineData(7, 3)]
    [InlineData(12, 4)]
    [InlineData(26, 7)]
    public void Every_insertion_matches_the_preview_including_row_wraps(int count, int columns)
    {
        var slots = new StickerSlots(count, columns, 252.5, 275);
        for (var source = 0; source < count; source++)
        for (var destination = 0; destination < count; destination++)
        {
            var order = Enumerable.Range(0, count).ToList();
            var gap = StickerSlots.InsertionGap(source, destination);
            order.RemoveAt(source);
            order.Insert(gap > source ? gap - 1 : gap, source);
            Assert.Equal(source, order[destination]);

            for (var index = 0; index < count; index++)
            {
                var preview = StickerSlots.PreviewIndex(index, source, destination);
                Assert.Equal(order.IndexOf(index), preview);
                var centre = new Point((index % columns + 0.5) * slots.Width, (index / columns + 0.5) * slots.Height);
                Assert.Equal(preview, slots.HitTest(centre + slots.Offset(index, preview), index));
            }
        }
    }
}
