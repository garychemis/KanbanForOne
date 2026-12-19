using static KanbanForOne.Controls.KanbanColumnControl;

namespace KanbanForOne.Tests;

public sealed class ColumnDropGapTests
{
    private static readonly DropBounds[] Visible =
    [
        new(840, 0, 112),
        new(841, 112, 284),
        new(842, 284, 362)
    ];

    [Theory]
    [InlineData(-30, 840, 6)]
    [InlineData(80, 841, 110)]
    [InlineData(185, 841, 110)]
    [InlineData(210, 842, 282)]
    [InlineData(800, 843, 360)]
    public void Scrolled_variable_height_cards_keep_their_absolute_insertion_indices(
        double pointer, int index, double center)
    {
        Assert.Equal((index, center), FindDropGap(Visible, pointer, -1));
    }

    [Theory]
    [InlineData(57, 840, 840)]
    [InlineData(59, 840, 841)]
    [InlineData(51, 841, 841)]
    [InlineData(49, 841, 840)]
    [InlineData(400, 840, 843)]
    [InlineData(10, 843, 840)]
    public void Crossings_are_stable_when_the_pointer_pauses_or_reverses(
        double pointer, int previous, int index)
    {
        var gap = FindDropGap(Visible, pointer, previous);
        Assert.Equal(index, gap.Index);
        Assert.Equal(gap, FindDropGap(Visible, pointer, gap.Index));
    }

    [Fact]
    public void Partially_visible_first_card_keeps_its_original_midpoint_after_pixel_scroll()
    {
        DropBounds[] cards = [new(98, -40, 72), new(99, 72, 164)];
        Assert.Equal(98, FindDropGap(cards, 13, -1).Index);
        Assert.Equal((99, 70d), FindDropGap(cards, 15, -1));
    }

    [Fact]
    public void Pending_realization_cannot_turn_a_drop_into_an_append()
    {
        Assert.Equal(-1, FindDropGap([], 300, 842).Index);
    }
}
