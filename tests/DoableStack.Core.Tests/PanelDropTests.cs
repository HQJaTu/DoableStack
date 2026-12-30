namespace DoableStack.Core.Tests;

public class PanelDropTests
{
    // 0 #1 NOW · 1 a · 2 b · 3 #2 NEXT · 4 c · 5 STACK · 6 d · 7 WAITING · 8 w · 9 INBOX · 10 x
    private readonly WorkStack _stack = new();
    private readonly IReadOnlyList<PanelRow> _rows;
    private readonly Guid _x;

    public PanelDropTests()
    {
        foreach (var title in new[] { "d", "c", "a" }) _stack.NowSolo(_stack.Capture(title).Id);
        _stack.NowParallel(_stack.Capture("b").Id);
        _stack.Wait(_stack.Capture("w").Id, "Matti");
        _x = _stack.Capture("x").Id;
        _rows = PanelRows.Build(_stack, "");
    }

    private string Levels => string.Join(" | ", _stack.Levels.Select(l => string.Join(" ", l.Select(t => t.Title))));

    private PanelDrop At(int row, double within = 0.5) => PanelDrop.At(_rows, row, within)!;

    [Fact]
    public void A_header_stands_for_its_action()
    {
        Assert.Equal(new(DropAction.NowSolo, 0, 0), At(0));
        Assert.Equal(new(DropAction.NextUp, 3, 3), At(3));
        Assert.Equal(new(DropAction.Bottom, 5, 5), At(5));
        Assert.Equal(new(DropAction.Wait, 7, 7), At(7));
    }

    [Fact]
    public void Anywhere_in_the_middle_of_a_level_joins_it_and_marks_the_whole_level()
    {
        var join = new PanelDrop(DropAction.Join, 1, 2, Level: 0);

        Assert.Equal(join, At(1, 0.5));
        Assert.Equal(join, At(1, 0.9)); // between two tasks of one level there is no gap
        Assert.Equal(join, At(2, 0.1));
    }

    [Fact]
    public void The_edge_of_a_level_is_the_gap_beside_it()
    {
        Assert.Equal(new(DropAction.Between, 1, 1, DropMark.LineAbove, 0), At(1, 0.1));
        Assert.Equal(new(DropAction.Between, 2, 2, DropMark.LineBelow, 1), At(2, 0.9));
        Assert.Equal(new(DropAction.Between, 4, 4, DropMark.LineAbove, 1), At(4, 0.1));
    }

    [Fact]
    public void A_waiting_task_marks_only_itself() => Assert.Equal(new(DropAction.Wait, 8, 8), At(8));

    [Fact]
    public void Below_the_last_row_is_the_bottom_of_the_stack() =>
        Assert.Equal(new(DropAction.Bottom, 10, 10, DropMark.LineBelow), At(11));

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(-1)]
    public void Nothing_can_be_dropped_on_the_inbox_or_outside(int row) => Assert.Null(PanelDrop.At(_rows, row, 0.5));

    [Fact]
    public void A_hint_belongs_to_its_section()
    {
        var empty = PanelRows.Build(new WorkStack(), "press X");

        Assert.Equal(new(DropAction.NowSolo, 1, 1), PanelDrop.At(empty, 1, 0.5));
    }

    [Theory]
    [InlineData(0, 0.5, "x | a b | c | d")]
    [InlineData(2, 0.9, "a b | x | c | d")]
    [InlineData(3, 0.5, "a b | x | c | d")]
    [InlineData(4, 0.5, "a b | c x | d")]
    [InlineData(11, 0, "a b | c | d | x")]
    public void Dropping_puts_the_task_where_the_mark_was(int row, double within, string levels)
    {
        Assert.Equal(PlaceResult.Ok, At(row, within).Run(_stack, _x));
        Assert.Equal(levels, Levels);
    }

    [Fact]
    public void A_full_level_refuses()
    {
        _stack.NowParallel(_stack.Capture("third").Id);

        Assert.Equal(PlaceResult.LevelFull, At(1).Run(_stack, _x));
    }

    [Fact]
    public void Waiting_needs_a_name_first() => Assert.Throws<InvalidOperationException>(() => At(7).Run(_stack, _x));
}
